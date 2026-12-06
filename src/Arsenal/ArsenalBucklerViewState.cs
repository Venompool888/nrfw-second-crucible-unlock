using System;
using System.Collections.Generic;
using Il2CppMoon.Forsaken;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace Arsenal
{
    internal static partial class ArsenalBucklerRepair
    {
        private static bool _hooksInstalled;
        private sealed class BoomerangVisualState
        {
            internal ulong OwnerRaw;
            internal bool VisualBuilt;
            internal bool CountedHandShield;
            internal GameObject VisualHost;
            internal readonly List<MeshRenderer> HiddenPhysicalRenderers = new();
            internal Quaternion BaseAlignRotation = Quaternion.identity;
            internal float SpinAngleDeg;
        }

        private static readonly Dictionary<IntPtr, ulong> ShieldOwnerByView = new();
        private static readonly Dictionary<ulong, HeroShieldView> EquippedShieldByOwner = new();
        private static readonly Dictionary<ulong, int> ActiveFlyingCountByOwner = new();
        private static readonly Dictionary<ulong, float> HiddenDeadlineByOwner = new();
        private static readonly Dictionary<IntPtr, BoomerangVisualState> ActiveBoomerangViews = new();

        internal static void ResetRuntimeState()
        {
            BeginSimulation();
            _hooksInstalled = false;
            _projectileIdx = _transformIdx = -1;
            ResetViewState();
        }

        static partial void OnResetFeedback();
        static partial void OnUiTickTelemetry();
        internal static void TickUiTelemetry() => OnUiTickTelemetry();

        internal static void ResetViewState()
        {
            foreach (var ptr in new List<IntPtr>(ActiveBoomerangViews.Keys))
            {
                try { CleanupBoomerangVisual(ptr); }
                catch (Exception e) { ReportError("view-reset", e); }
            }
            ShieldOwnerByView.Clear();
            EquippedShieldByOwner.Clear();
            ActiveFlyingCountByOwner.Clear();
            HiddenDeadlineByOwner.Clear();
            ActiveBoomerangViews.Clear();
            OnResetFeedback();
        }

        private static void CleanupBoomerangVisual(IntPtr ptr)
        {
            if (!ActiveBoomerangViews.Remove(ptr, out var state)) return;

            // Each step isolated so one failure never leaves the pooled view or the hand shield half-restored.
            try
            {
                if (state.VisualHost != null) UnityObject.Destroy(state.VisualHost);
            }
            catch (Exception e) { ReportError("proj-view-cleanup-host", e); }
            state.VisualHost = null;

            for (int i = 0; i < state.HiddenPhysicalRenderers.Count; ++i)
            {
                try
                {
                    var mr = state.HiddenPhysicalRenderers[i];
                    if (mr != null) mr.enabled = true;
                }
                catch (Exception e) { ReportError("proj-view-cleanup-renderer", e); }
            }
            state.HiddenPhysicalRenderers.Clear();

            // Only undo what AttachShieldSpinVisual actually counted (it can return early before hiding).
            if (state.OwnerRaw != 0 && state.CountedHandShield)
            {
                state.CountedHandShield = false;
                if (ActiveFlyingCountByOwner.TryGetValue(state.OwnerRaw, out int count) && count > 1)
                {
                    ActiveFlyingCountByOwner[state.OwnerRaw] = count - 1;
                }
                else
                {
                    ActiveFlyingCountByOwner.Remove(state.OwnerRaw);
                    HiddenDeadlineByOwner.Remove(state.OwnerRaw);
                    if (EquippedShieldByOwner.TryGetValue(state.OwnerRaw, out var shieldView) && shieldView != null)
                    {
                        var shieldGo = shieldView.Shield;
                        if (shieldGo != null && !shieldGo.activeSelf)
                            shieldGo.SetActive(true);
                    }
                }
            }
        }

    }
}
