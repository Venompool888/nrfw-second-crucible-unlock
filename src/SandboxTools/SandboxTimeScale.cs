using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace SandboxTools
{
    public sealed partial class SandboxToolsMod
    {
        private static void SetRequestedTimeScale(float value)
        {
            if (Nrfw.HookFaults.Disabled(nameof(OnUpdate)) || Nrfw.HookFaults.Disabled(nameof(MonitorTimeScale))) return;
            float clamped = SandboxToolsPolicy.ClampTimeScale(value);
            _requestedTimeScale = clamped;
            if (MathF.Abs(clamped - SandboxToolsPolicy.DefaultTimeScale) < 0.005f)
            {
                ResetTimeScaleSafe("user-reset");
            }
            else
            {
                if (!_timeScaleOverrideActive) _savedTimeScale = Time.timeScale;
                _timeScaleOverrideActive = true;
                UnityEngine.Time.timeScale = clamped;
                SetStatus("时间缩放：" + clamped.ToString("0.00", CultureInfo.InvariantCulture) + "x");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MonitorTimeScale()
        {
            try
            {
                if (Nrfw.HookFaults.Disabled(nameof(MonitorTimeScale)) || !_timeScaleOverrideActive) return;
                UpdateTimeScaleSafety();
                Nrfw.HookFaults.Success(nameof(MonitorTimeScale));
            }
            catch (Exception e)
            {
                RecordRuntimeError(nameof(MonitorTimeScale), e);
                ResetTimeScaleSafe("time-guard-fault");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void UpdateTimeScaleSafety()
        {
            if (!_timeScaleOverrideActive) return;

            PlayerCamera camera = FindLocalPlayerCamera();
            bool menuOpen = IsAnyMenuOpen(camera);
            bool overlayBlocking = camera != null && camera.m_playerControllerView != null && camera.m_playerControllerView.OverlayBlockingInput;
            bool inCinematic = camera != null && camera.CinematicWeight > 0.01f;

            TimeScaleEvaluation eval = SandboxToolsPolicy.EvaluateTimeScale(
                _requestedTimeScale,
                false, // T-135: no Sandbox panel on the excavation line, so any override auto-resets to the saved baseline.
                menuOpen,
                overlayBlocking,
                inCinematic);

            if (eval.AutoReset)
            {
                ResetTimeScaleSafe(eval.Reason);
                return;
            }

            if (MathF.Abs(UnityEngine.Time.timeScale - eval.EffectiveScale) > 0.002f)
            {
                UnityEngine.Time.timeScale = eval.EffectiveScale;
            }
        }

        private static void ResetTimeScaleSafe(string reason)
        {
            if (_timeScaleOverrideActive || MathF.Abs(_requestedTimeScale - SandboxToolsPolicy.DefaultTimeScale) > 0.001f)
            {
                try
                {
                    if (_timeScaleOverrideActive) Time.timeScale = _savedTimeScale;
                    _requestedTimeScale = SandboxToolsPolicy.DefaultTimeScale;
                    _timeScaleOverrideActive = false;
                    Log("timeScale restored=" + _savedTimeScale + "; reason=" + reason);
                }
                catch (Exception e) { RecordRuntimeError(nameof(ResetTimeScaleSafe), e); }
            }
        }
    }
}
