using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace BossRematch
{
    internal sealed class LiveBossStatus
    {
        public string BossKey { get; set; }
        public long StrategyGuid { get; set; }
        public int BattleState { get; set; }
        public bool DirectorLoaded { get; set; }
        public bool SpawnerLoaded { get; set; }
        public DateTime LastSeenUtc { get; set; }
        public DateTime? DefeatedSinceUtc { get; set; }
        public int ResetCount { get; set; }
    }

    /// <summary>
    /// Module A: Runtime-only overworld Boss rematch & in-place arena/spawner reset.
    /// Never writes save files, never clears QuestSteps, and never strips WorldEvents from the save.
    /// Automatically suspends all runtime overrides if a multiplayer session is detected.
    /// </summary>
    internal static class BossRematchRuntime
    {
        private sealed class ManualResetRequest
        {
            public bool Force;
            public DateTime RequestedUtc;
        }

        private static BossRematchConfig _config;
        private static bool _enabled;
        private static int _errors;
        private static int _lastVerifiedFrame = -1;

        // 0 = undecided, 1 = single-player allowed, 2 = multiplayer blocked
        private static volatile int _sessionState;
        private static bool _mpWarningLogged;

        private static readonly ConcurrentDictionary<string, LiveBossStatus> LiveStatus =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, ManualResetRequest> PendingDirectorResets =
            new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, ManualResetRequest> PendingSpawnerRespawns =
            new(StringComparer.OrdinalIgnoreCase);
        private static volatile string[] _pendingKeysCache = Array.Empty<string>();

        internal static bool IsSinglePlayerAllowedNow => _sessionState == 1;
        internal static bool IsMultiplayerBlockedNow => _sessionState == 2;
        internal static int LoadedDirectorCount
        {
            get
            {
                int count = 0;
                DateTime cutoff = DateTime.UtcNow.AddSeconds(-5);
                foreach (var kv in LiveStatus)
                    if (kv.Value.DirectorLoaded && kv.Value.LastSeenUtc >= cutoff)
                        count++;
                return count;
            }
        }

        internal static void Install(HarmonyLib.Harmony owner, BossRematchConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _errors = 0;
            _lastVerifiedFrame = -1;
            _sessionState = 0;
            _mpWarningLogged = false;
            LiveStatus.Clear();
            PendingDirectorResets.Clear();
            PendingSpawnerRespawns.Clear();

            BossRematchLog.Patch(
                owner,
                typeof(BossBattleDirectorStrategyData),
                "IsBossAlreadyDefeated",
                new[] { typeof(Frame) },
                typeof(BossRematchRuntime),
                postfix: nameof(AfterIsBossAlreadyDefeated),
                expectedReturnType: typeof(bool));

            BossRematchLog.Patch(
                owner,
                typeof(BossBattleDirectorStrategyData),
                "IsBossBlockedByConditions",
                new[] { typeof(Frame) },
                typeof(BossRematchRuntime),
                postfix: nameof(AfterIsBossBlockedByConditions),
                expectedReturnType: typeof(bool));

            BossRematchLog.Patch(
                owner,
                typeof(NpcSpawnerData),
                "DoesMeetSpawnConditions",
                new[] { typeof(Frame), typeof(NpcInstanceData), typeof(NpcSpawnerData.SpawnFlags) },
                typeof(BossRematchRuntime),
                postfix: nameof(AfterDoesMeetSpawnConditions),
                expectedReturnType: typeof(bool));

            BossRematchLog.Patch(
                owner,
                typeof(BossBattleDirector),
                "Update",
                new[] { typeof(Frame) },
                typeof(BossRematchRuntime),
                postfix: nameof(AfterBossBattleDirectorUpdate),
                expectedReturnType: typeof(void));

            BossRematchLog.Patch(
                owner,
                typeof(BossEnemySpawnerOverride),
                "OnUpdateEntityInstance",
                new[] { typeof(Frame), typeof(FP), typeof(EntityRef) },
                typeof(BossRematchRuntime),
                postfix: nameof(AfterBossSpawnerUpdate),
                expectedReturnType: typeof(void));

            _enabled = true;
            BossRematchLog.Write("[rematch] installed 5 runtime hooks (BossBattleDirectorStrategyData, NpcSpawnerData, BossBattleDirector, BossEnemySpawnerOverride); bosses=" +
                BossRematchPolicy.OverworldBosses.Length);
        }

        internal static void ResetSession()
        {
            _sessionState = 0;
            _lastVerifiedFrame = -1;
            _mpWarningLogged = false;
            LiveStatus.Clear();
            PendingDirectorResets.Clear();
            PendingSpawnerRespawns.Clear();
            _pendingKeysCache = Array.Empty<string>();
        }

        internal static bool RequestManualReset(string bossKey, bool force)
        {
            if (!BossRematchPolicy.TryGetBossByKey(bossKey, out var spec))
                return false;
            if (!IsSinglePlayerAllowedNow)
            {
                BossRematchLog.Write("[rematch] manual reset ignored (single-player check not satisfied): " + spec.Key);
                return false;
            }

            var req = new ManualResetRequest { Force = force, RequestedUtc = DateTime.UtcNow };
            PendingDirectorResets[spec.Key] = req;
            PendingSpawnerRespawns[spec.Key] = req;
            RebuildPendingKeysCache();
            BossRematchLog.Write("[rematch] queued in-place reset: boss=" + spec.Key + "; force=" + force);
            return true;
        }

        internal static int RequestManualResetAllLoaded(bool force)
        {
            if (!IsSinglePlayerAllowedNow) return 0;
            int queued = 0;
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-5);
            foreach (var kv in LiveStatus)
            {
                if ((kv.Value.DirectorLoaded || kv.Value.SpawnerLoaded) && kv.Value.LastSeenUtc >= cutoff)
                {
                    if (RequestManualReset(kv.Key, force))
                        queued++;
                }
            }
            return queued;
        }

        internal static LiveBossStatus GetStatus(string bossKey)
        {
            return LiveStatus.TryGetValue(bossKey, out var st) ? st : null;
        }

        private static bool EvaluateSessionSinglePlayer(Frame frame)
        {
            if (frame == null) return false;
            try
            {
                if (frame.IsVerified)
                {
                    int number = frame.Number;
                    if (_lastVerifiedFrame >= 0 && number < _lastVerifiedFrame)
                    {
                        ResetSession();
                        BossRematchLog.Write("[rematch] detected new simulation session (frame=" + number + ")");
                    }
                    _lastVerifiedFrame = number;
                }
            }
            catch (Exception)
            {
            }

            if (_sessionState != 0) return _sessionState == 1;

            bool verified = false;
            try { verified = frame.IsVerified; } catch (Exception) { }
            if (!verified) return false;

            bool? isOffline = null;
            int connected = 1;
            try
            {
                var game = frame.Game;
                if (game != null) isOffline = game.IsOffline;
            }
            catch (Exception)
            {
            }
            if (!isOffline.HasValue)
            {
                try { isOffline = frame.IsAuthoritativeVerified; } catch (Exception) { }
            }
            try { connected = frame.PlayerConnectedCount; } catch (Exception) { }

            bool allowed = BossRematchPolicy.IsSinglePlayerAllowed(isOffline, connected);
            _sessionState = allowed ? 1 : 2;
            if (!allowed && !_mpWarningLogged)
            {
                _mpWarningLogged = true;
                BossRematchLog.Write("[rematch] single-player guard ACTIVE: online/multiplayer session detected (offline=" +
                    (isOffline.HasValue ? isOffline.Value.ToString() : "?") + "; connected=" + connected + "); runtime Boss rematch suspended.");
            }
            else if (allowed)
            {
                BossRematchLog.Write("[rematch] session verified as single-player (offline=" + isOffline + "; connected=" + connected + ")");
            }
            return allowed;
        }

        private static IReadOnlyCollection<string> SnapshotPendingKeys() => _pendingKeysCache;

        private static void RebuildPendingKeysCache()
        {
            if (PendingDirectorResets.IsEmpty && PendingSpawnerRespawns.IsEmpty)
            {
                _pendingKeysCache = Array.Empty<string>();
                return;
            }
            var keys = new List<string>();
            foreach (var k in PendingDirectorResets.Keys) keys.Add(k);
            foreach (var k in PendingSpawnerRespawns.Keys)
                if (!keys.Contains(k)) keys.Add(k);
            _pendingKeysCache = keys.Count == 0 ? Array.Empty<string>() : keys.ToArray();
        }

        private static void AfterIsBossAlreadyDefeated(BossBattleDirectorStrategyData __instance, Frame __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !__result || __instance == null || __0 == null || _config == null) return;
            try
            {
                bool sp = EvaluateSessionSinglePlayer(__0);
                long stratGuid = __instance.Guid.Value;
                if (BossRematchPolicy.ShouldBypassDefeatCheck(
                    stratGuid,
                    sp,
                    _config.AutoRematchAll.Value,
                    _config.SnapshotEnabledBossKeys(),
                    SnapshotPendingKeys()))
                {
                    __result = false;
                }
            }
            catch (Exception e)
            {
                RecordError("IsBossAlreadyDefeated", e);
            }
        }

        private static void AfterIsBossBlockedByConditions(BossBattleDirectorStrategyData __instance, Frame __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !__result || __instance == null || __0 == null || _config == null) return;
            try
            {
                bool sp = EvaluateSessionSinglePlayer(__0);
                long stratGuid = __instance.Guid.Value;
                if (BossRematchPolicy.ShouldBypassDefeatCheck(
                    stratGuid,
                    sp,
                    _config.AutoRematchAll.Value,
                    _config.SnapshotEnabledBossKeys(),
                    SnapshotPendingKeys()))
                {
                    __result = false;
                }
            }
            catch (Exception e)
            {
                RecordError("IsBossBlockedByConditions", e);
            }
        }

        private static void AfterDoesMeetSpawnConditions(Frame __0, NpcInstanceData __1, NpcSpawnerData.SpawnFlags __2, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result || __0 == null || __1 == null || _config == null) return;
            try
            {
                bool sp = EvaluateSessionSinglePlayer(__0);
                long spawnerOverrideGuid = __1.SpawnerOverride.Id.Value;
                if (spawnerOverrideGuid == 0L) return;
                if (BossRematchPolicy.ShouldBypassSpawnerConditions(
                    spawnerOverrideGuid,
                    sp,
                    _config.AutoRematchAll.Value,
                    _config.SnapshotEnabledBossKeys(),
                    SnapshotPendingKeys()))
                {
                    __result = true;
                }
            }
            catch (Exception e)
            {
                RecordError("DoesMeetSpawnConditions", e);
            }
        }

        private static void AfterBossBattleDirectorUpdate(BossBattleDirector __instance, Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null || __0 == null || _config == null) return;
            try
            {
                bool sp = EvaluateSessionSinglePlayer(__0);
                long stratGuid = __instance.StrategyData.Id.Value;
                if (!BossRematchPolicy.TryGetBossByStrategyGuid(stratGuid, out var spec)) return;

                int state = (int)__instance.GetBattleState(__0);
                DateTime now = DateTime.UtcNow;

                var status = LiveStatus.GetOrAdd(spec.Key, _ => new LiveBossStatus
                {
                    BossKey = spec.Key,
                    StrategyGuid = stratGuid,
                });
                status.StrategyGuid = stratGuid;
                status.BattleState = state;
                status.DirectorLoaded = true;
                status.LastSeenUtc = now;

                if (state == BossRematchPolicy.BossStateDefeated)
                {
                    if (!status.DefeatedSinceUtc.HasValue)
                        status.DefeatedSinceUtc = now;
                }
                else
                {
                    status.DefeatedSinceUtc = null;
                }

                if (!sp || !__0.IsVerified) return;

                bool doReset = false;
                bool forceReset = false;
                string reason = null;

                if (PendingDirectorResets.TryGetValue(spec.Key, out var req))
                {
                    if (BossRematchPolicy.ShouldAllowManualReset(state, sp, req.Force))
                    {
                        PendingDirectorResets.TryRemove(spec.Key, out _);
                        RebuildPendingKeysCache();
                        doReset = true;
                        forceReset = req.Force;
                        reason = req.Force ? "manual-force" : "manual";
                    }
                    else if ((now - req.RequestedUtc).TotalSeconds > 10.0)
                    {
                        PendingDirectorResets.TryRemove(spec.Key, out _);
                        RebuildPendingKeysCache();
                    }
                }
                else
                {
                    bool enabled = BossRematchPolicy.IsBossRematchEnabled(
                        spec.Key, _config.AutoRematchAll.Value, _config.SnapshotEnabledBossKeys());
                    double elapsed = status.DefeatedSinceUtc.HasValue ? (now - status.DefeatedSinceUtc.Value).TotalSeconds : 0.0;
                    if (BossRematchPolicy.ShouldAutoResetDirector(
                        state, enabled, sp, elapsed, _config.RematchCooldownSeconds.Value))
                    {
                        doReset = true;
                        forceReset = false;
                        reason = state == BossRematchPolicy.BossStateUnavailable ? "auto-unavailable" : "auto-cooldown";
                    }
                }

                if (!doReset) return;

                if (forceReset)
                    __instance.DestroyAllAssociatedEnemiesForRespawn(__0);

                __instance.SetState(__0, BossBattleState.Inactive, default);
                __instance.ResetDestructiblesInArena(__0);
                PendingSpawnerRespawns[spec.Key] = new ManualResetRequest { Force = forceReset, RequestedUtc = now };
                RebuildPendingKeysCache();
                status.DefeatedSinceUtc = null;
                status.BattleState = BossRematchPolicy.BossStateInactive;
                status.ResetCount++;

                BossRematchLog.Write("[rematch] reset director in-place: boss=" + spec.Key +
                    "; strat=" + stratGuid + "; prevState=" + state + "; reason=" + reason + "; count=" + status.ResetCount);
            }
            catch (Exception e)
            {
                RecordError("BossBattleDirector.Update", e);
            }
        }

        private static void AfterBossSpawnerUpdate(BossEnemySpawnerOverride __instance, Frame __0, FP __1, EntityRef __2)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null || __0 == null || _config == null) return;
            try
            {
                bool sp = EvaluateSessionSinglePlayer(__0);
                long overrideGuid = __instance.Guid.Value;
                if (!BossRematchPolicy.TryGetBossBySpawnerOverrideGuid(overrideGuid, out var spec)) return;

                DateTime now = DateTime.UtcNow;
                var status = LiveStatus.GetOrAdd(spec.Key, _ => new LiveBossStatus
                {
                    BossKey = spec.Key,
                    StrategyGuid = spec.PrimaryStrategyGuid,
                });
                status.SpawnerLoaded = true;
                status.LastSeenUtc = now;

                if (!sp || !__0.IsVerified) return;

                if (!PendingSpawnerRespawns.TryRemove(spec.Key, out var req)) return;
                RebuildPendingKeysCache();

                if (req.Force)
                    NpcSpawnerData.DespawnAllEntitiesForSpawner(__0, __2);

                __instance.Respawn(__0, __2);
                bool spawned = __instance.TrySpawnEntityForSpawner(__0, __2, NpcSpawnerData.SpawnFlags.ForceSpawn);
                BossRematchLog.Write("[rematch] spawner respawned in-place: boss=" + spec.Key +
                    "; override=" + overrideGuid + "; spawnerEntity=" + __2.Raw + "; force=" + req.Force + "; spawned=" + spawned);
            }
            catch (Exception e)
            {
                RecordError("BossEnemySpawnerOverride.OnUpdateEntityInstance", e);
            }
        }

        private static void RecordError(string source, Exception error)
        {
            if (++_errors <= 5)
                BossRematchLog.Write("[rematch] ERROR in " + source + ": " + error.GetType().Name + ": " + error.Message);
            if (_errors >= 5)
            {
                _enabled = false;
                BossRematchLog.Write("[rematch] disabled after 5 errors; restart required");
            }
        }
    }
}
