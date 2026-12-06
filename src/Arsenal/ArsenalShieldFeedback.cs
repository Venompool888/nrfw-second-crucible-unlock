using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Timeline;

namespace Arsenal
{
    /// <summary>
    /// Synchronized audio feedback for all 11 shield runes (T-131): re-times placeholder
    /// MoonTimeline sound/shake tracks on TimelineActionView.OnStartView in Quantum timeline
    /// seconds to match Bone 1006 frames under TimeScaleRegions, and triggers pitch-preserving
    /// impact feedback from HeroShieldView.OnUpdate using null-safe m_runningTimeline.CurrentTime.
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

        internal static void PrepareTimeline(TimelineActionView timelineView)
        {
            if (!Enabled || timelineView == null || timelineView.Pointer == IntPtr.Zero) return;
            long actionGuid = timelineView.QuantumAsset?.AssetGuid.Value ?? 0L;
            if (!ArsenalShieldPolishCatalog.ByActionGuid.TryGetValue(actionGuid, out var spec)) return;

            var timeline = timelineView.EffectiveTimeline ?? timelineView.Timeline ?? timelineView.GetComponent<MoonTimeline>();
            var records = timeline?.EntityRecords;
            if (records == null) return;

            ArsenalShieldPolishCatalog.ComputeTimelineAudioRetiming(
                spec, out float[] weaponSwings, out float voiceShoutSec, out float muteAfterSec);

            int weaponIdx = 0;
            int voiceIdx = 0;
            int foleyIdx = 0;
            int count = records.Count;
            for (int i = 0; i < count; ++i)
            {
                var record = records[i];
                var start = record?.StartConstraint;
                var item = record?.TimelineItem;
                if (start == null || item == null) continue;

                float targetOffset;
                bool matched = false;
                if (item.TryCast<WwiseQBridgeWeaponAnimator>() != null)
                {
                    targetOffset = weaponIdx < weaponSwings.Length ? weaponSwings[weaponIdx] : muteAfterSec;
                    ++weaponIdx;
                    matched = true;
                }
                else if (item.TryCast<WwiseVoiceAnimator>() != null)
                {
                    targetOffset = voiceIdx == 0 ? voiceShoutSec : muteAfterSec;
                    ++voiceIdx;
                    matched = true;
                }
                else if (item.TryCast<WwiseFoleyAnimator>() != null)
                {
                    targetOffset = foleyIdx == 0 ? 0.04f : muteAfterSec;
                    ++foleyIdx;
                    matched = true;
                }
                else if (item.TryCast<WwiseFootstepAnimator>() != null)
                {
                    targetOffset = muteAfterSec;
                    matched = true;
                }
                else if ((item.TryCast<Il2CppSystem.Object>()?.GetIl2CppType()?.Name ?? string.Empty).EndsWith("CameraShake", StringComparison.Ordinal))
                {
                    targetOffset = muteAfterSec;
                    matched = true;
                }
                else
                {
                    targetOffset = 0.0f;
                }

                if (!matched) continue;

                start.TimeOffset = targetOffset;
                var end = record.EndConstraint;
                if (end != null && end.ConstrainedTo.Value == -1)
                    end.TimeOffset = targetOffset + 0.35f;
            }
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

                var runningTimeline = actionView.TryCast<TimelineActionView>()?.m_runningTimeline;
                float playbackTime = runningTimeline != null ? runningTimeline.CurrentTime : actionView.ActionViewTime;
                tracker.Advance(actionView.Pointer, actionGuid, playbackTime, PendingCues);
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
