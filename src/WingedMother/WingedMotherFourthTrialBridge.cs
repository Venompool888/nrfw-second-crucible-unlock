using System;
using System.Reflection;
using System.Threading;
using Il2CppQuantum;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Zero-coupling reflection bridge subscribing to <c>CrucibleUnlock.FourthTrialBossApi</c> v1 (T-185).
    /// Allows <c>NRFWWingedMother</c> to adopt Fourth Trial Floor 1 scene-owned Winged Mother encounters
    /// without referencing <c>CrucibleUnlock.dll</c>; degrades cleanly to standalone F7 mode when absent.
    /// </summary>
    internal static class WingedMotherFourthTrialBridge
    {
        private static readonly object Sync = new();
        private static readonly FourthTrialApiReflectionBinding Binding = new();
        private static bool _attemptLogged;
        private static int _dispatchErrorCount;

        internal static bool IsBound => Binding.IsBound;

        internal static void TryAttach()
        {
            lock (Sync)
            {
                if (Binding.IsBound) return;

                Type apiType = FindFourthTrialBossApiType();
                if (apiType == null)
                {
                    if (!_attemptLogged)
                    {
                        _attemptLogged = true;
                        WingedMotherLog.Info("[fourth-trial] CrucibleUnlock.FourthTrialBossApi not present; running in standalone F7 mode only");
                    }
                    return;
                }

                bool ok = Binding.TryBind(
                    apiType,
                    OnEncounterPrepared,
                    OnBossesSpawned,
                    OnBattleEnteredPending,
                    OnBattleCleared,
                    OnEncounterReset,
                    OnDispatchError,
                    out string status);

                if (ok)
                {
                    _attemptLogged = true;
                    WingedMotherLog.Info("[fourth-trial] attached reflection bridge to " + apiType.FullName + " (" + status + ")");
                }
                else if (!_attemptLogged)
                {
                    _attemptLogged = true;
                    WingedMotherLog.Warn("[fourth-trial] reflection bridge degraded to standalone F7 mode (" + status + ")");
                }
            }
        }

        internal static void Detach()
        {
            lock (Sync)
            {
                bool wasBound = Binding.IsBound;
                Binding.Detach();
                _attemptLogged = false;
                Interlocked.Exchange(ref _dispatchErrorCount, 0);
                if (wasBound)
                    WingedMotherLog.Info("[fourth-trial] detached reflection bridge");
            }
        }

        private static Type FindFourthTrialBossApiType()
        {
            Assembly[] assemblies;
            try
            {
                assemblies = AppDomain.CurrentDomain.GetAssemblies();
            }
            catch (Exception)
            {
                return null;
            }

            for (int i = 0; i < assemblies.Length; ++i)
            {
                Assembly asm = assemblies[i];
                if (asm == null) continue;
                try
                {
                    string name = asm.GetName().Name;
                    if (!string.Equals(name, "CrucibleUnlock", StringComparison.OrdinalIgnoreCase))
                        continue;
                    Type found = asm.GetType(WingedMotherFourthTrialPolicy.ApiTypeFullName, throwOnError: false);
                    if (found != null) return found;
                }
                catch (Exception)
                {
                }
            }

            // Fallback scan in case assembly name differs in a repackaged host.
            for (int i = 0; i < assemblies.Length; ++i)
            {
                Assembly asm = assemblies[i];
                if (asm == null) continue;
                try
                {
                    Type found = asm.GetType(WingedMotherFourthTrialPolicy.ApiTypeFullName, throwOnError: false);
                    if (found != null) return found;
                }
                catch (Exception)
                {
                }
            }

            return null;
        }

        private static void OnEncounterPrepared(FourthTrialEncounterPayload payload)
        {
            if (payload == null) return;
            WingedMotherSimulation.OnFourthTrialEncounterPrepared(payload.FrameObj as Frame, payload);
        }

        private static void OnBossesSpawned(FourthTrialEncounterPayload payload)
        {
            if (payload == null) return;
            WingedMotherSimulation.OnFourthTrialBossesSpawned(payload.FrameObj as Frame, payload);
        }

        private static void OnBattleEnteredPending(FourthTrialEncounterPayload payload)
        {
            if (payload == null) return;
            WingedMotherSimulation.OnFourthTrialBattleEnteredPending(payload.FrameObj as Frame, payload);
        }

        private static void OnBattleCleared(FourthTrialEncounterPayload payload)
        {
            if (payload == null) return;
            WingedMotherSimulation.OnFourthTrialBattleCleared(payload.FrameObj as Frame, payload);
        }

        private static void OnEncounterReset()
        {
            WingedMotherSimulation.OnFourthTrialEncounterReset();
        }

        private static void OnDispatchError(string detail)
        {
            int count = Interlocked.Increment(ref _dispatchErrorCount);
            if (count <= 10)
                WingedMotherLog.Warn("[fourth-trial] event dispatch error (" + count + "): " + detail);
        }
    }
}
