using System;
using Il2CppQuantum;
using Nrfw;

namespace CrucibleUnlock
{
    internal static class CrucibleOnlineGate
    {
        private static volatile bool _slimmingEnabled = true;
        private static volatile bool _slimmedOnline;

        internal static bool SlimmingEnabled => _slimmingEnabled;
        internal static bool SlimmedOnline => _slimmedOnline;

        internal static void Configure(bool slimmingEnabled, string signature, Action<string> log, Action<string> warn)
        {
            _slimmingEnabled = slimmingEnabled;
            _slimmedOnline = false;
            OnlineSlimmingCoordinator.RegisterMod(
                OnlineSlimmingPolicy.ModCrucible,
                "试炼解锁",
                signature,
                slimmingEnabled,
                isOfflineOnly: false,
                OnVerdictChanged,
                log,
                warn);
        }

        internal static void Shutdown()
        {
            _slimmedOnline = false;
            OnlineSlimmingCoordinator.UnregisterMod(OnlineSlimmingPolicy.ModCrucible, notifyRoom: false);
        }

        internal static bool IsAllowed(Frame frame)
        {
            if (frame != null)
                return OnlineSlimmingCoordinator.IsModAllowed(
                    OnlineSlimmingPolicy.ModCrucible,
                    OnlineSlimmingCoordinator.TryReadOffline(frame));

            return !_slimmedOnline;
        }

        internal static int GetSlimStateVersion() => OnlineSlimmingCoordinator.GetStateVersion();

        internal static string[] GetSlimmedDisplayNames() => OnlineSlimmingCoordinator.GetSlimmedDisplayNames();

        private static void OnVerdictChanged(bool allowed, string detail)
        {
            bool slimmed = OnlineSlimmingCoordinator.IsInOnlineRoom() && !allowed;
            _slimmedOnline = slimmed;
            TrialRepairLog.Write(detail);
            if (!allowed)
                BrokenVowCompleteRepair.RevertIfApplied();
        }
    }
}
