using System;
using System.Collections.Concurrent;
using System.Threading;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Targeted quest-step read overrides and playlist remap for Fourth Trial direct Broken Vow portal.
    // Never writes a quest/save, creates a Frame, or reads Unity objects from simulation callbacks.
    // T-043: every answer depends only on the Frame passed in (through the resolver, which
    // reads Frame content and this game's OnInit result) and on installation. No simulation
    // callback changes module state: an error fails closed for that call only.
    internal static class FourthTrialEntry
    {
        internal const long TargetStepGuid = FourthTrialPolicy.FourthStepGuid;
        internal const long OriginalPlaylistGuid = FourthTrialPolicy.OriginalPlaylistGuid;
        internal const long PrivatePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid;
        internal const string OwnerId = "NRFW.CrucibleUnlock.FourthTrialEntry";

        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static volatile bool _installed;
        private static Func<Frame, InfiniteDungeonPlaylist> _resolveReadyPlaylist;
        private static Action<string> _log, _error;
        private static readonly ConcurrentQueue<string> PendingErrors = new ConcurrentQueue<string>();
        private static int _reportedErrors;
        private static int _reportedStates;

        internal static bool Enabled => _enabled;

        internal static void Install(Func<Frame, InfiniteDungeonPlaylist> resolveReadyPlaylist,
            Action<string> log, Action<string> error)
        {
            if (resolveReadyPlaylist == null) throw new ArgumentNullException(nameof(resolveReadyPlaylist));
            if (log == null) throw new ArgumentNullException(nameof(log));
            if (error == null) throw new ArgumentNullException(nameof(error));
            if (_harmony != null) throw new InvalidOperationException("Fourth entry is already installed.");

            _resolveReadyPlaylist = resolveReadyPlaylist;
            _log = log;
            _error = error;
            while (PendingErrors.TryDequeue(out _)) { }
            _reportedErrors = 0;
            _reportedStates = 0;
            _enabled = false;

            var harmony = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(harmony, typeof(QuestAPI), "IsQuestStepComplete",
                    new[] { typeof(Frame), typeof(AssetRefGameQuestStepData) }, typeof(FourthTrialEntry),
                    prefix: nameof(QuestPrefix), returnType: typeof(bool));
                TrialRepairLog.Patch(harmony, typeof(QuantumConditionQuestStepState), "ConditionPassedInternal",
                    new[] { typeof(Frame), typeof(EntityRef) }, typeof(FourthTrialEntry),
                    prefix: nameof(ConditionPrefix), returnType: typeof(bool));
                TrialRepairLog.Patch(harmony, typeof(InfiniteDungeonDirector), "SelectNextPlaylist",
                    new[] { typeof(Frame) }, typeof(FourthTrialEntry),
                    postfix: nameof(AfterSelectNextPlaylist), returnType: typeof(InfiniteDungeonPlaylist));
                _harmony = harmony;
                _installed = true;
                _enabled = true;
                SafeInvoke(_log, "[fourth-entry] installed targeted fourth-step reads and source remap; readiness from the current Frame content only; source=" + PrivatePlaylistGuid);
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

        // Ready, Absent and Foreign/sealed are told apart and logged (verified frames
        // only, once per change) by FourthTrialRuntime; anything but Ready fails closed.
        private static InfiniteDungeonPlaylist ResolveReady(Frame frame)
        {
            if (!_enabled || frame == null) return null;
            var playlist = _resolveReadyPlaylist(frame);
            if (playlist == null) return null;
            if (playlist.Guid.Value != PrivatePlaylistGuid || (int)playlist.PlaylistType != 2)
                throw new InvalidOperationException("Fourth entry readiness returned a foreign source or non-BossRush playlist.");
            return playlist;
        }

        private static bool QuestPrefix(Frame __0, AssetRefGameQuestStepData __1, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            if (!_installed) return true;
            try
            {
                if (__1.Id.Value != TargetStepGuid) return true;
                __result = ResolveReady(__0) != null;
                return false;
            }
            catch (Exception error)
            {
                RecordError(__0, error);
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
                RecordError(__0, error);
                if (!matched) return true;
                __result = invert;
                return false;
            }
        }

        private static void AfterSelectNextPlaylist(Frame __0, ref InfiniteDungeonPlaylist __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || __0 == null || __result == null) return;
            bool matched = false;
            try
            {
                if (__result.Guid.Value != OriginalPlaylistGuid ||
                    InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value != TargetStepGuid)
                    return;
                matched = true;
                // Absent, Foreign or sealed: null, never the vanilla fourth playlist.
                var replacement = ResolveReady(__0);
                __result = replacement;
                if (replacement != null && __0.IsVerified)
                    ReportState(4, "SOURCE REMAPPED fourth playlist to private Broken Vow BossRush; frame=" + __0.Number);
            }
            catch (Exception error)
            {
                RecordError(__0, error);
                if (matched) __result = null;
            }
        }

        private static void ReportState(int state, string message)
        {
            int prior;
            do
            {
                prior = Volatile.Read(ref _reportedStates);
                if ((prior & state) != 0) return;
            } while (Interlocked.CompareExchange(ref _reportedStates, prior | state, prior) != prior);
            TrialRepairLog.Write("[fourth-entry] " + message + "; step=" + TargetStepGuid + "; source=" + PrivatePlaylistGuid);
        }

        // T-043 error rule (TrialErrorPolicy): no latch. The failing call already answered
        // fail-closed (reads false, inverted condition true, remap null); later calls answer
        // from the Frame again. A sticky seal in a process static is not in the Frame or its
        // snapshots, so a late joiner or a peer resetting from a snapshot would never see it.
        // Only verified frames are reported (bounded).
        private static void RecordError(Frame frame, Exception error)
        {
            bool verified = false;
            int number = -1;
            try
            {
                if (frame != null)
                {
                    verified = frame.IsVerified;
                    number = frame.Number;
                }
            }
            catch { verified = false; }
            if (!TrialErrorPolicy.ShouldReport(verified, Volatile.Read(ref _reportedErrors))) return;
            if (Interlocked.Increment(ref _reportedErrors) > TrialErrorPolicy.MaxVerifiedReports) return;
            PendingErrors.Enqueue("[fourth-entry] read error on VERIFIED frame " + number +
                "; failed closed for this call only (reads false, source remap blocked), no seal. " +
                "If the cause is Frame content every peer fails the same call; if it is local to this peer, THIS PEER MAY DESYNC at this frame: " +
                error.GetType().Name + ": " + error.Message);
        }

        internal static void Flush()
        {
            for (int i = 0; i < 8 && PendingErrors.TryDequeue(out var error); ++i) SafeInvoke(_error, error);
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
