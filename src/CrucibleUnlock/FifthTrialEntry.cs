using System;
using System.Threading;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Targeted quest-step read overrides, playlist verification, wave-director progression
    // diagnostics, and repeatable boss-defeat guard for Fifth Trial (BossHorde 7-boss gauntlet).
    // Never writes a quest/save, creates a Frame, or reads Unity objects from simulation callbacks.
    internal static class FifthTrialEntry
    {
        internal const long TargetStepGuid = FifthTrialPolicy.FifthStepGuid;
        internal const long FifthPlaylistGuid = FifthTrialPolicy.FifthPlaylistGuid;
        internal const string OwnerId = "NRFW.CrucibleUnlock.FifthTrialEntry";

        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static volatile bool _installed;
        private static Func<Frame, InfiniteDungeonPlaylist> _resolveReadyPlaylist;
        private static Action<string> _log, _error;
        private static string _pendingError;
        private static int _errorRecorded;
        private static int _reportedStates;
        private static int _clearedWavesInFloor;

        internal static bool Enabled => _enabled;

        internal static void Install(
            Func<Frame, InfiniteDungeonPlaylist> resolveReadyPlaylist,
            Action<string> log,
            Action<string> error)
        {
            if (resolveReadyPlaylist == null) throw new ArgumentNullException(nameof(resolveReadyPlaylist));
            if (log == null) throw new ArgumentNullException(nameof(log));
            if (error == null) throw new ArgumentNullException(nameof(error));
            if (_harmony != null) throw new InvalidOperationException("Fifth entry is already installed.");

            _resolveReadyPlaylist = resolveReadyPlaylist;
            _log = log;
            _error = error;
            _pendingError = null;
            _errorRecorded = 0;
            _reportedStates = 0;
            _clearedWavesInFloor = 0;
            _enabled = false;

            var harmony = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(harmony, typeof(QuestAPI), "IsQuestStepComplete",
                    new[] { typeof(Frame), typeof(AssetRefGameQuestStepData) }, typeof(FifthTrialEntry),
                    prefix: nameof(QuestPrefix), returnType: typeof(bool));
                TrialRepairLog.Patch(harmony, typeof(QuantumConditionQuestStepState), "ConditionPassedInternal",
                    new[] { typeof(Frame), typeof(EntityRef) }, typeof(FifthTrialEntry),
                    prefix: nameof(ConditionPrefix), returnType: typeof(bool));
                TrialRepairLog.Patch(harmony, typeof(InfiniteDungeonDirector), "SelectNextPlaylist",
                    new[] { typeof(Frame) }, typeof(FifthTrialEntry),
                    postfix: nameof(AfterSelectNextPlaylist), returnType: typeof(InfiniteDungeonPlaylist));
                TrialRepairLog.Patch(harmony, typeof(InfiniteDungeonHordePlaylistRuleDirector), "OnCerimCryptFloorStarted",
                    new[] { typeof(Frame), typeof(int) }, typeof(FifthTrialEntry),
                    postfix: nameof(AfterHordeFloorStarted));
                TrialRepairLog.Patch(harmony, typeof(InfiniteDungeonHordePlaylistRuleDirector), "OnWaveSpawnCleared",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(int), typeof(QBoolean) }, typeof(FifthTrialEntry),
                    postfix: nameof(AfterHordeWaveCleared));
                TrialRepairLog.Patch(harmony, typeof(BossBattleDirectorStrategyData), "IsBossAlreadyDefeated",
                    new[] { typeof(Frame) }, typeof(FifthTrialEntry),
                    postfix: nameof(AfterIsBossAlreadyDefeated), returnType: typeof(bool));
                TrialRepairLog.Patch(harmony, typeof(BossBattleDirector), "ActivateWaveBasedBoss",
                    new[] { typeof(Frame), typeof(BossBattleDirectorStrategyData) }, typeof(FifthTrialEntry),
                    postfix: nameof(AfterActivateWaveBasedBoss));

                _harmony = harmony;
                _installed = true;
                _enabled = true;
                SafeInvoke(_log, "[fifth-entry] installed fifth-step read overrides, BossHorde wave hooks and repeatability guard; playlist=" + FifthPlaylistGuid);
            }
            catch (Exception installError)
            {
                _enabled = false;
                _installed = false;
                try { harmony.UnpatchSelf(); }
                catch (Exception rollbackError) { throw new AggregateException(installError, rollbackError); }
                throw;
            }
        }

        private static InfiniteDungeonPlaylist ResolveReady(Frame frame)
        {
            if (!_enabled || frame == null) return null;
            var playlist = _resolveReadyPlaylist(frame);
            if (playlist == null)
            {
                ReportState(1, "WAIT current Frame BossHorde playlist verification");
                return null;
            }
            if (playlist.Guid.Value != FifthPlaylistGuid || (int)playlist.PlaylistType != FifthTrialPolicy.PlaylistTypeBossHorde)
                throw new InvalidOperationException("Fifth entry readiness returned an unexpected playlist or non-BossHorde type.");
            ReportState(2, "READY fifth-step condition; BossHorde 7-boss playlist verified");
            return playlist;
        }

        private static bool QuestPrefix(Frame __0, AssetRefGameQuestStepData __1, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            if (!_installed || __1.Id.Value != TargetStepGuid) return true;
            try
            {
                __result = ResolveReady(__0) != null;
                return false;
            }
            catch (Exception error)
            {
                RecordError(error);
                __result = false;
                return false;
            }
        }

        private static bool ConditionPrefix(QuantumConditionQuestStepState __instance, Frame __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            if (!_installed || __instance == null) return true;
            bool matched = false;
            bool invert = false;
            try
            {
                if (__instance.Step.Id.Value != TargetStepGuid || (int)__instance.State != 2) return true;
                invert = __instance.Invert;
                matched = true;
                __result = (ResolveReady(__0) != null) != invert;
                return false;
            }
            catch (Exception error)
            {
                RecordError(error);
                if (!matched) return true;
                __result = invert;
                return false;
            }
        }

        private static void AfterSelectNextPlaylist(Frame __0, ref InfiniteDungeonPlaylist __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || __0 == null) return;
            bool matched = false;
            try
            {
                if (InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value != TargetStepGuid)
                    return;
                matched = true;
                var ready = ResolveReady(__0);
                __result = ready;
                if (ready != null)
                    ReportState(4, "SELECTED native BossHorde playlist for fifth statue");
            }
            catch (Exception error)
            {
                RecordError(error);
                if (matched) __result = null;
            }
        }

        private static void AfterHordeFloorStarted(InfiniteDungeonHordePlaylistRuleDirector __instance, Frame __0, int __1)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null || __0 == null || !__0.IsVerified) return;
            try
            {
                if (!__instance.IsDirectorActive(__0)) return;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!FifthTrialPolicy.IsBossHordePlaylist(source)) return;
                _clearedWavesInFloor = 0;
                TrialRepairLog.Write("[fifth-trial] FLOOR_STARTED index=" + __1 + "; playlist=" + source +
                    "; ruleDirector=" + __instance.StrategyData.Id.Value + "; expectedBosses=" + FifthTrialPolicy.ExpectedBossCount);
            }
            catch (Exception error) { RecordError(error); }
        }

        private static void AfterHordeWaveCleared(
            InfiniteDungeonHordePlaylistRuleDirector __instance,
            Frame __0,
            EntityRef __1,
            int __2,
            QBoolean __3)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null || __0 == null || !__0.IsVerified) return;
            try
            {
                if (!__instance.IsDirectorActive(__0)) return;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!FifthTrialPolicy.IsBossHordePlaylist(source)) return;

                int cleared = Interlocked.Increment(ref _clearedWavesInFloor);
                bool finalWave = (bool)__3;
                bool finished = InfiniteDungeonAPI.IsCurrentRoomFinished(__0);
                TrialRepairLog.Write("[fifth-trial] WAVE_CLEARED spawner=" + __1.Raw + "; waveIndex=" + __2 +
                    "; clearedCount=" + cleared + "; isFinalWave=" + finalWave + "; roomFinished=" + finished);

                if (FifthTrialPolicy.ShouldMarkBossHordeFloorFinished(
                    __0.IsVerified, true, source, cleared, FifthTrialPolicy.ExpectedBossCount, finished))
                {
                    InfiniteDungeonAPI.FinishCurrentRoom(__0);
                    TrialRepairLog.Write("[fifth-trial] FALLBACK_ROOM_FINISHED cleared=" + cleared + "/" + FifthTrialPolicy.ExpectedBossCount);
                }
            }
            catch (Exception error) { RecordError(error); }
        }

        // Prevent OnKilledWorldEventFlagDataLinks (notably Executioner's bossEncounterStates flag)
        // from blocking repeatable Fifth Trial BossHorde runs without touching player save flags.
        private static void AfterIsBossAlreadyDefeated(BossBattleDirectorStrategyData __instance, Frame __0, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !__result || __instance == null || __0 == null) return;
            try
            {
                bool inRun = InfiniteDungeonAPI.IsCrucibleRunInProgress(__0);
                long source = inRun ? InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value : 0L;
                if (FifthTrialPolicy.ShouldBypassDefeatedCheck(_enabled, inRun, source, __instance.Guid.Value))
                {
                    __result = false;
                    ReportState(8, "BYPASSED world-event defeated flag for repeatable BossHorde strategy=" + __instance.Guid.Value);
                }
            }
            catch (Exception error) { RecordError(error); }
        }

        private static void AfterActivateWaveBasedBoss(BossBattleDirector __instance, Frame __0, BossBattleDirectorStrategyData __1)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null || __0 == null || __1 == null || !__0.IsVerified) return;
            try
            {
                if (!InfiniteDungeonAPI.IsCrucibleRunInProgress(__0)) return;
                long source = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!FifthTrialPolicy.IsBossHordePlaylist(source)) return;
                if (!FifthTrialPolicy.TryGetBossDirector(__1.Guid.Value, out var spec)) return;

                var state = __instance.GetBattleState(__0);
                if (BossBattleDirector.IsActiveState(state) || state == BossBattleState.Pending)
                {
                    TrialRepairLog.Write("[fifth-trial] BOSS_WAVE_ACTIVE boss=" + spec.Name +
                        "; wave=" + spec.WaveIndex + "; strategy=" + spec.StrategyGuid +
                        "; zone=" + spec.ZoneGuid + "; bossType=" + spec.BossBattleType +
                        "; state=" + state);
                }
            }
            catch (Exception error) { RecordError(error); }
        }

        private static void ReportState(int state, string message)
        {
            int prior;
            do
            {
                prior = Volatile.Read(ref _reportedStates);
                if ((prior & state) != 0) return;
            } while (Interlocked.CompareExchange(ref _reportedStates, prior | state, prior) != prior);
            TrialRepairLog.Write("[fifth-entry] " + message + "; step=" + TargetStepGuid + "; playlist=" + FifthPlaylistGuid);
        }

        private static void RecordError(Exception error)
        {
            _enabled = false;
            if (Interlocked.CompareExchange(ref _errorRecorded, 1, 0) == 0)
                Interlocked.Exchange(ref _pendingError, "[fifth-entry] unavailable after read error; fifth route sealed until shutdown: " +
                    error.GetType().Name + ": " + error.Message);
        }

        internal static void Flush()
        {
            string error = Interlocked.Exchange(ref _pendingError, null);
            if (error != null) SafeInvoke(_error, error);
        }

        internal static void StopWithoutUnityReads()
        {
            _enabled = false;
            _installed = false;
        }

        private static void SafeInvoke(Action<string> callback, string value)
        {
            try { callback?.Invoke(value); } catch { }
        }
    }
}
