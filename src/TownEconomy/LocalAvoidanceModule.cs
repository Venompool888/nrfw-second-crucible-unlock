using System;
using System.Globalization;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.Avoidance;

namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        // Module C: Experimental native ORCA/RVO local avoidance engine (default OFF).
        // Registers Il2CppQuantum.Avoidance.LocalAvoidanceSystem in SystemSetup.CreateSystems postfix and configures SimulationConfig.Ai.
        private static void ApplyLocalAvoidanceOnCreateSystems(SimulationConfig config, ref Il2CppReferenceArray<SystemBase> systems)
        {
            if (!_avoidance.Enabled) return;
            if (config == null || systems == null) return;

            var ai = config.Ai;
            if (ai == null)
            {
                Write("avoidance SKIP: SimulationConfig.Ai is null");
                return;
            }

            ai.AvoidanceEnabled = true;
            ai.AvoidanceMaxAgents = _avoidance.MaxAgents;
            ai.AvoidanceMaxObstacles = _avoidance.MaxObstacles;
            ai.AvoidanceUpdateInterval = _avoidance.UpdateInterval;

            var horizon = ai.AvoidanceTimeHorizon;
            horizon.RawValue = TownEconomyPolicy.FloatToFpRaw(_avoidance.TimeHorizon);
            ai.AvoidanceTimeHorizon = horizon;

            var boundScale = ai.AvoidanceBoundRadiusScale;
            boundScale.RawValue = TownEconomyPolicy.FloatToFpRaw(_avoidance.BoundRadiusScale);
            ai.AvoidanceBoundRadiusScale = boundScale;

            var targetType = Il2CppType.Of<LocalAvoidanceSystem>();
            for (int i = 0; i < systems.Length; ++i)
            {
                var existing = systems[i];
                if (existing != null && existing.GetIl2CppType().Equals(targetType))
                {
                    Write("avoidance LocalAvoidanceSystem already present at index=" + i + "; AiConfig updated");
                    return;
                }
            }

            var instance = new LocalAvoidanceSystem();
            var next = new Il2CppReferenceArray<SystemBase>(systems.Length + 1);
            for (int i = 0; i < systems.Length; ++i) next[i] = systems[i];
            next[systems.Length] = instance;
            systems = next;

            Write("avoidance registered LocalAvoidanceSystem at index=" + (systems.Length - 1)
                + "; AvoidanceEnabled=true MaxAgents=" + _avoidance.MaxAgents
                + " MaxObstacles=" + _avoidance.MaxObstacles
                + " UpdateInterval=" + _avoidance.UpdateInterval
                + " TimeHorizon=" + _avoidance.TimeHorizon.ToString("0.###", CultureInfo.InvariantCulture)
                + " BoundRadiusScale=" + _avoidance.BoundRadiusScale.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static void DisableAvoidanceForOnlineSession(Frame f)
        {
            if (!_avoidance.Enabled || f?.SimulationConfig?.Ai == null) return;
            if (!f.SimulationConfig.Ai.AvoidanceEnabled) return;
            f.SimulationConfig.Ai.AvoidanceEnabled = false;
            Write("avoidance disabled in online session (solo_only_guard)");
        }
    }
}
