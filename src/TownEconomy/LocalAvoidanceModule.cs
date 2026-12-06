using System;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using Il2CppQuantum.Avoidance;

namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        private static bool _nativeAvoidance, _avoidanceFault;
        private static volatile bool _avoidanceActive;
        private static LocalAvoidanceSystem _localSystem;

        private static void SnapshotAvoidance(Il2CppReferenceArray<SystemBase> systems)
        {
            _avoidance = _avoidance with { Enabled = AvoidancePrefEnabled };
            _nativeAvoidance = false;
            if (_avoidance.Enabled)
            {
                var type = Il2CppType.Of<LocalAvoidanceSystem>();
                for (int i = 0; i < systems.Length; i++)
                    if (systems[i]?.GetIl2CppType().Equals(type) == true) { _nativeAvoidance = true; break; }
            }
            Write($"ORCA realm pref={_avoidance.Enabled} native={_nativeAvoidance} active=False");
        }

        // CreateSystems has no Frame and cannot authorize an offline system-array mutation.
        // Update (05F8E990) takes its inputs from the frame; never run a second copy of a native system.
        private static void TickAvoidance(Frame f)
        {
            if (!_avoidance.Enabled || _avoidanceFault || _nativeAvoidance) return;
            try
            {
                if (!Nrfw.FrameWriteGate.Allows(f)) { _avoidanceActive = false; return; }
                var ai = f.SimulationConfig?.Ai;
                if (ai == null) return;
                _localSystem ??= new LocalAvoidanceSystem();
                var on = ai.AvoidanceEnabled;
                var agents = ai.AvoidanceMaxAgents; var obstacles = ai.AvoidanceMaxObstacles;
                var interval = ai.AvoidanceUpdateInterval;
                var horizon = ai.AvoidanceTimeHorizon; var bound = ai.AvoidanceBoundRadiusScale;
                try
                {
                    ai.AvoidanceMaxAgents = _avoidance.MaxAgents;
                    ai.AvoidanceMaxObstacles = _avoidance.MaxObstacles;
                    ai.AvoidanceUpdateInterval = _avoidance.UpdateInterval;
                    var h = horizon; h.RawValue = TownEconomyPolicy.FloatToFpRaw(_avoidance.TimeHorizon); ai.AvoidanceTimeHorizon = h;
                    var b = bound; b.RawValue = TownEconomyPolicy.FloatToFpRaw(_avoidance.BoundRadiusScale); ai.AvoidanceBoundRadiusScale = b;
                    ai.AvoidanceEnabled = true;
                    _localSystem.Update(f);
                }
                finally
                {
                    ai.AvoidanceEnabled = on; ai.AvoidanceBoundRadiusScale = bound; ai.AvoidanceTimeHorizon = horizon;
                    ai.AvoidanceUpdateInterval = interval; ai.AvoidanceMaxObstacles = obstacles; ai.AvoidanceMaxAgents = agents;
                }
                if (!_avoidanceActive) Write("ORCA realm active=True frame=" + f.Number);
                _avoidanceActive = true;
            }
            catch (Exception e) { _avoidanceActive = false; _avoidanceFault = true; LogError("ORCA fused", e); }
        }
    }
}
