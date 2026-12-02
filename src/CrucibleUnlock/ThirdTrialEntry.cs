using System;
using System.Collections.Concurrent;
using System.Threading;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Targeted read overrides and a source selection remap. Never writes a quest/save,
    // creates a Frame, or reads Unity objects from the simulation thread.
    // T-043: every answer depends only on the Frame passed in (through the resolver, which
    // reads Frame content and this game's OnInit result) and on installation. No simulation
    // callback changes module state: an error fails closed for that call only.
    // Unity view readiness is never an input here; it is only exposed to view code.
    internal static class ThirdTrialEntry
    {
        internal const long TargetStepGuid = 3364572276970703445L;
        internal const long OriginalPlaylistGuid = 5973112006018325L;
        internal const long PrivatePlaylistGuid = -611686018427287904L;
        internal const string OwnerId = "NRFW.CrucibleUnlock.ThirdTrialEntry";
        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static volatile bool _installed;
        private static Func<Frame, InfiniteDungeonPlaylist> _resolveReadyPlaylist;
        private static Func<bool> _currentViewsReady;
        private static Action<string> _log, _error;
        private static readonly ConcurrentQueue<string> PendingErrors = new ConcurrentQueue<string>();
        private static int _reportedErrors;
        private static int _reportedEntryStates;
        internal static bool Enabled => _enabled;

        // View-side only (RitualViewRepair bowl presentation). Process-local Unity state:
        // it must never feed a simulation decision, and a failure here never seals the route.
        internal static bool CurrentViewsReady
        {
            get
            {
                if (!_enabled) return false;
                try { return _currentViewsReady(); }
                catch { return false; }
            }
        }

        internal static void Install(Func<Frame, InfiniteDungeonPlaylist> resolveReadyPlaylist,
            Func<bool> currentViewsReady, Action<string> log, Action<string> error)
        {
            if (resolveReadyPlaylist == null) throw new ArgumentNullException(nameof(resolveReadyPlaylist));
            if (currentViewsReady == null) throw new ArgumentNullException(nameof(currentViewsReady));
            if (log == null) throw new ArgumentNullException(nameof(log));
            if (error == null) throw new ArgumentNullException(nameof(error));
            if (_harmony != null) throw new InvalidOperationException("Third entry is already installed.");
            _resolveReadyPlaylist = resolveReadyPlaylist; _currentViewsReady = currentViewsReady;
            _log = log; _error = error; while (PendingErrors.TryDequeue(out _)) { } _reportedErrors = 0; _reportedEntryStates = 0; _enabled = false;
            var harmony = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(harmony, typeof(QuestAPI), "IsQuestStepComplete",
                    new[] { typeof(Frame), typeof(AssetRefGameQuestStepData) }, typeof(ThirdTrialEntry),
                    prefix: nameof(QuestPrefix), returnType: typeof(bool));
                TrialRepairLog.Patch(harmony, typeof(QuantumConditionQuestStepState), "ConditionPassedInternal",
                    new[] { typeof(Frame), typeof(EntityRef) }, typeof(ThirdTrialEntry),
                    prefix: nameof(ConditionPrefix), returnType: typeof(bool));
                TrialRepairLog.Patch(harmony, typeof(InfiniteDungeonDirector), "SelectNextPlaylist",
                    new[] { typeof(Frame) }, typeof(ThirdTrialEntry),
                    postfix: nameof(AfterSelectNextPlaylist), returnType: typeof(InfiniteDungeonPlaylist));
                _harmony = harmony; _installed = true; _enabled = true;
                SafeInvoke(_log, "[third-entry] installed targeted third-step reads and source remap; readiness from the current Frame content only (views are presentation only); source=" + PrivatePlaylistGuid);
            }
            catch (Exception installError)
            {
                _enabled = false; _installed = false;
                try { harmony.UnpatchSelf(); }
                catch (Exception rollbackError) { throw new AggregateException(installError, rollbackError); }
                throw;
            }
        }

        // Ready, Absent and Foreign/sealed are told apart and logged (verified frames
        // only, once per change) by ThirdTrialRuntime; anything but Ready fails closed.
        private static InfiniteDungeonPlaylist ResolveReady(Frame frame)
        {
            if (!_enabled || frame == null) return null;
            var playlist = _resolveReadyPlaylist(frame);
            if (playlist == null) return null;
            if (playlist.Guid.Value != PrivatePlaylistGuid || (int)playlist.PlaylistType != 1)
                throw new InvalidOperationException("Third entry readiness returned a foreign source or non-Roguelite playlist.");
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
            catch (Exception error) { RecordError(__0, error); __result = false; return false; }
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
                // Inverted completion conditions remain true when unavailable.
                __result = invert; return false;
            }
        }

        private static void AfterSelectNextPlaylist(Frame __0, ref InfiniteDungeonPlaylist __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_installed || __0 == null || __result == null) return;
            bool matched = false;
            try
            {
                // Both predicted and verified generation consume the same source. Respect
                // any other mod that already selected a different source for this key.
                if (__result.Guid.Value != OriginalPlaylistGuid ||
                    InfiniteDungeonAPI.GetSelectedPlaylistKey(__0).Id.Value != TargetStepGuid) return;
                matched = true;
                var replacement = ResolveReady(__0);
                // Native UpdateGenerating explicitly tests a null selection before
                // FinishGenerating and guards its later Guid read. Block the stripped
                // Horde source even on saves that already completed the third step
                // (Absent, Foreign or sealed: null, never the vanilla third playlist).
                __result = replacement;
                if (replacement != null && __0.IsVerified)
                    ReportState(8, "SOURCE REMAPPED original Horde to private ten-room playlist; frame=" + __0.Number);
            }
            catch (Exception error) { RecordError(__0, error); if (matched) __result = null; }
        }

        private static void ReportState(int state, string message)
        {
            int prior;
            do
            {
                prior=Volatile.Read(ref _reportedEntryStates);
                if((prior & state)!=0) return;
            } while(Interlocked.CompareExchange(ref _reportedEntryStates,prior | state,prior)!=prior);
            TrialRepairLog.Write("[third-entry] "+message+"; step="+TargetStepGuid+"; source="+PrivatePlaylistGuid);
        }

        // T-043 error rule (TrialErrorPolicy): no latch. The failing call already answered
        // fail-closed (completion false, inverted condition true, remap null); later calls
        // answer from the Frame again. A sticky seal in a process static is not in the Frame
        // or its snapshots, so a late joiner or a peer resetting from a snapshot would never
        // see it and would answer differently. Only verified frames are reported (bounded).
        private static void RecordError(Frame frame, Exception error)
        {
            bool verified = false;
            int number = -1;
            try
            {
                if (frame != null) { verified = frame.IsVerified; number = frame.Number; }
            }
            catch { verified = false; }
            if (!TrialErrorPolicy.ShouldReport(verified, Volatile.Read(ref _reportedErrors))) return;
            if (Interlocked.Increment(ref _reportedErrors) > TrialErrorPolicy.MaxVerifiedReports) return;
            PendingErrors.Enqueue("[third-entry] readiness/read error on VERIFIED frame " + number +
                "; failed closed for this call only (completion false, original Horde selection blocked), no seal. " +
                "If the cause is Frame content every peer fails the same call; if it is local to this peer, THIS PEER MAY DESYNC at this frame: " +
                error.GetType().Name + ": " + error.Message);
        }
        internal static void Flush()
        {
            for (int i = 0; i < 8 && PendingErrors.TryDequeue(out var error); ++i) SafeInvoke(_error, error);
        }
        internal static void StopWithoutUnityReads() { _enabled = false; _installed = false; }
        internal static void Dispose()
        {
            StopWithoutUnityReads(); Flush();
            var harmony = _harmony;
            if (harmony == null) return;
            harmony.UnpatchSelf(); _harmony = null;
        }
        private static void SafeInvoke(Action<string> callback, string value)
        { try { callback?.Invoke(value); } catch { } }
    }
}
