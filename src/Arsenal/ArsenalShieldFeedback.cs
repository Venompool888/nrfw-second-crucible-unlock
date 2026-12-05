using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;

namespace Arsenal
{
    /// <summary>
    /// Audio &amp; camera-shake feedback for all 11 shield runes (T-131), piggybacking cleanly
    /// on the existing HeroShieldView.OnUpdate hook (zero new Harmony hooks on ActionView).
    /// </summary>
    internal static class ArsenalShieldFeedback
    {
        internal static volatile bool Enabled = true;
        private const float ShakePulseDurationSeconds = 0.14f;

        private static readonly Dictionary<IntPtr, ShieldFeedbackTracker> TrackersByShieldView = new();
        private static readonly Dictionary<IntPtr, PlayerCameraShake> ShakeCacheByActionView = new();
        private static readonly List<int> PendingCues = new(4);
        private static PlayerCameraShake _activeShake;
        private static IntPtr _activeShakeViewPtr;
        private static float _activeShakeStopTime;

        internal static void Reset()
        {
            StopActiveShake();
            TrackersByShieldView.Clear();
            ShakeCacheByActionView.Clear();
            PendingCues.Clear();
        }

        internal static void ClearShield(IntPtr shieldViewPtr)
        {
            StopActiveShake();
            if (shieldViewPtr != IntPtr.Zero)
                TrackersByShieldView.Remove(shieldViewPtr);
        }

        private static void StopActiveShake()
        {
            var active = _activeShake;
            _activeShake = null;
            _activeShakeViewPtr = IntPtr.Zero;
            _activeShakeStopTime = 0.0f;
            if (active == null) return;
            try { active.OnStopPlayback(); }
            catch { /* pooled/destroyed shake views already stop via OnDisable */ }
        }

        internal static void Tick(HeroShieldView shieldView)
        {
            // Always expire active shake before early returns so rumble never gets stuck after an action ends.
            if (_activeShake != null && UnityEngine.Time.unscaledTime >= _activeShakeStopTime)
                StopActiveShake();

            if (!Enabled || shieldView == null || shieldView.Pointer == IntPtr.Zero) return;
            try
            {
                var heroView = shieldView.HeroView;
                if (heroView == null)
                {
                    StopActiveShake();
                    return;
                }
                var actionView = heroView.CurrentActionLayerActionView;
                if (actionView == null || actionView.Pointer == IntPtr.Zero)
                {
                    StopActiveShake();
                    if (TrackersByShieldView.TryGetValue(shieldView.Pointer, out var idleTracker))
                        idleTracker.Reset();
                    return;
                }

                long actionGuid = actionView.QuantumAsset?.AssetGuid.Value ?? 0L;
                if (!ArsenalShieldPolishCatalog.ByActionGuid.TryGetValue(actionGuid, out var spec))
                {
                    StopActiveShake();
                    if (TrackersByShieldView.TryGetValue(shieldView.Pointer, out var otherTracker))
                        otherTracker.Reset();
                    return;
                }

                if (_activeShake != null && actionView.Pointer != _activeShakeViewPtr)
                    StopActiveShake();

                if (!TrackersByShieldView.TryGetValue(shieldView.Pointer, out var tracker))
                {
                    if (TrackersByShieldView.Count >= 32) TrackersByShieldView.Clear();
                    tracker = new ShieldFeedbackTracker();
                    TrackersByShieldView[shieldView.Pointer] = tracker;
                }

                tracker.Advance(actionView.Pointer, actionGuid, actionView.ActionViewTime, PendingCues);
                if (PendingCues.Count == 0) return;

                var shake = ResolveCameraShake(actionView);
                var audio = shieldView.AudioCompanion;

                for (int i = 0; i < PendingCues.Count; ++i)
                {
                    var cue = spec.ViewCues[PendingCues[i]];
                    if (shake != null && cue.ShakeStrength > 0.0f)
                    {
                        StopActiveShake();
                        shake.Strength = System.Math.Min(cue.ShakeStrength, 0.85f);
                        shake.SetCurrentShakeTime(0.0f);
                        shake.OnStartPlayback();
                        _activeShake = shake;
                        _activeShakeViewPtr = actionView.Pointer;
                        _activeShakeStopTime = UnityEngine.Time.unscaledTime + ShakePulseDurationSeconds;
                    }
                    if (cue.PlayImpactAudio && audio != null)
                        audio.PlayBlockerImpactSound();
                }
            }
            catch (Exception e)
            {
                ArsenalMod.Error("shield-feedback", e);
            }
        }

        private static PlayerCameraShake ResolveCameraShake(ActionView actionView)
        {
            IntPtr ptr = actionView.Pointer;
            if (ShakeCacheByActionView.TryGetValue(ptr, out var cached))
                return cached;

            if (ShakeCacheByActionView.Count >= 64)
                ShakeCacheByActionView.Clear();

            var shakeGo = actionView.gameObject;
            PlayerCameraShake shake = shakeGo == null
                ? null
                : shakeGo.GetComponentInChildren(Il2CppType.Of<PlayerCameraShake>(), true)?.TryCast<PlayerCameraShake>();
            ShakeCacheByActionView[ptr] = shake; // cache even if null to avoid per-frame scans
            return shake;
        }
    }
}
