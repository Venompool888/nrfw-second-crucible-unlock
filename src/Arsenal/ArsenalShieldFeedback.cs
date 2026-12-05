using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;

namespace Arsenal
{
    /// <summary>
    /// Impact audio feedback for all 11 shield runes (T-131), piggybacking cleanly
    /// on the existing HeroShieldView.OnUpdate hook (zero new Harmony hooks on ActionView).
    /// handles bounded hit-confirm shake &amp; rumble without duplicating active shake registrations).
    /// </summary>
    internal static class ArsenalShieldFeedback
    {
        internal static volatile bool Enabled = true;

        private static readonly Dictionary<IntPtr, ShieldFeedbackTracker> TrackersByShieldView = new();
        private static readonly List<int> PendingCues = new(4);

        internal static void Reset()
        {
            TrackersByShieldView.Clear();
            PendingCues.Clear();
        }

        internal static void ClearShield(IntPtr shieldViewPtr)
        {
            if (shieldViewPtr != IntPtr.Zero)
                TrackersByShieldView.Remove(shieldViewPtr);
        }

        internal static void Tick(HeroShieldView shieldView)
        {
            if (!Enabled || shieldView == null || shieldView.Pointer == IntPtr.Zero) return;
            try
            {
                var heroView = shieldView.HeroView;
                if (heroView == null) return;

                var actionView = heroView.CurrentActionLayerActionView;
                if (actionView == null || actionView.Pointer == IntPtr.Zero)
                {
                    if (TrackersByShieldView.TryGetValue(shieldView.Pointer, out var idleTracker))
                        idleTracker.Reset();
                    return;
                }

                long actionGuid = actionView.QuantumAsset?.AssetGuid.Value ?? 0L;
                if (!ArsenalShieldPolishCatalog.ByActionGuid.TryGetValue(actionGuid, out var spec))
                {
                    if (TrackersByShieldView.TryGetValue(shieldView.Pointer, out var otherTracker))
                        otherTracker.Reset();
                    return;
                }

                if (!TrackersByShieldView.TryGetValue(shieldView.Pointer, out var tracker))
                {
                    if (TrackersByShieldView.Count >= 32) TrackersByShieldView.Clear();
                    tracker = new ShieldFeedbackTracker();
                    TrackersByShieldView[shieldView.Pointer] = tracker;
                }

                tracker.Advance(actionView.Pointer, actionGuid, actionView.ActionViewTime, PendingCues);
                if (PendingCues.Count == 0) return;

                var audio = shieldView.AudioCompanion;
                if (audio == null) return;

                for (int i = 0; i < PendingCues.Count; ++i)
                {
                    var cue = spec.ViewCues[PendingCues[i]];
                    if (cue.PlayImpactAudio)
                        audio.PlayBlockerImpactSound();
                }
            }
            catch (Exception e)
            {
                ArsenalMod.Error("shield-feedback", e);
            }
        }
    }
}
