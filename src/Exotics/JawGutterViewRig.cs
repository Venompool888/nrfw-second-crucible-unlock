using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;

namespace NRFWExotics
{
    public sealed partial class ExoticsMod
    {
        private const int JawGutterActionAnimPriority = 10;
        private const int JawGutterRopeSegments = 12;
        private const int JawGutterRopePointCount = JawGutterRopeSegments + 1;

        private static readonly Dictionary<IntPtr, JawGutterRigState> JawGutterRigs = new();
        private static readonly HashSet<IntPtr> NonJawGutterWhipViews = new();
        private static readonly Dictionary<long, ClipAnimation> JawGutterClipCache = new();
        private static IntPtr _jgClipResolverPtr;
        private static bool _jawGutterViewDisabled;
        private static int _jawGutterViewErrors;

        private sealed class JawGutterRigState
        {
            public IntPtr ViewPtr;
            public HeroPlagueWhipView View;
            public GameObject WeaponRig;
            public Transform HookWeaponRig;
            public Transform OffhandPoint;
            public LineRenderer RopeLine;
            public SimpleRibbon RopeRibbon;

            public bool DefaultWeaponRigActive;
            public bool DefaultHookActive;
            public Vector3 DefaultHookLocalPos;
            public Quaternion DefaultHookLocalRot;
            public bool DefaultSimpleRibbonEnabled;
            public bool DefaultRopeLineEnabled;
            public bool DefaultUseWorldSpace;
            public int DefaultPositionCount;
            public float DefaultStartWidth;
            public float DefaultEndWidth;
            public Color DefaultStartColor;
            public Color DefaultEndColor;

            public bool IsDrivingRig;
            public long ActiveActionGuid;
            public int ActiveRequestId;
            public long PlayingAnimGuid;
            public IActiveAnimation ActivePlayback;

            public readonly float[] RopeX = new float[JawGutterRopePointCount];
            public readonly float[] RopeY = new float[JawGutterRopePointCount];
            public readonly float[] RopeZ = new float[JawGutterRopePointCount];
            public readonly Il2CppStructArray<Vector3> RopePoints = new(JawGutterRopePointCount);
        }

        private static Transform FindChildRecursive(Transform root, string exactName)
        {
            if (root == null) return null;
            int count = root.childCount;
            for (int i = 0; i < count; ++i)
            {
                var child = root.GetChild(i);
                if (child == null) continue;
                if (string.Equals(child.name, exactName, StringComparison.Ordinal))
                    return child;
                var nested = FindChildRecursive(child, exactName);
                if (nested != null) return nested;
            }
            return null;
        }

        private static bool IsJawGutterWhipView(HeroPlagueWhipView view)
        {
            if (view == null) return false;
            if (JawGutterRigs.ContainsKey(view.Pointer)) return true;
            if (NonJawGutterWhipViews.Contains(view.Pointer)) return false;
            if (view.name != null && view.name.IndexOf("jawGutter", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return FindChildRecursive(view.transform, "hookWeaponRig") != null;
        }

        private static void AfterHeroPlagueWhipViewEquip(HeroPlagueWhipView __instance)
        {
            if (!_enabled || _jawGutterViewDisabled || __instance == null) return;
            try
            {
                var ptr = __instance.Pointer;
                if (NonJawGutterWhipViews.Contains(ptr)) return;
                if (!IsJawGutterWhipView(__instance))
                {
                    NonJawGutterWhipViews.Add(ptr);
                    return;
                }

                var rig = new JawGutterRigState
                {
                    ViewPtr = ptr,
                    View = __instance,
                    WeaponRig = __instance.WeaponRig,
                    HookWeaponRig = FindChildRecursive(__instance.transform, "hookWeaponRig"),
                    OffhandPoint = FindChildRecursive(__instance.transform, "offhandPoint"),
                };

                var ropeTf = FindChildRecursive(__instance.transform, "ropeRibbon");
                if (ropeTf != null)
                {
                    rig.RopeRibbon = ropeTf.GetComponent<SimpleRibbon>();
                    rig.RopeLine = ropeTf.GetComponent<LineRenderer>();
                }
                if (rig.RopeLine == null)
                    rig.RopeLine = __instance.GetComponentInChildren<LineRenderer>(true);

                if (rig.WeaponRig != null)
                    rig.DefaultWeaponRigActive = rig.WeaponRig.activeSelf;

                if (rig.HookWeaponRig != null)
                {
                    rig.DefaultHookActive = rig.HookWeaponRig.gameObject.activeSelf;
                    rig.DefaultHookLocalPos = rig.HookWeaponRig.localPosition;
                    rig.DefaultHookLocalRot = rig.HookWeaponRig.localRotation;
                }

                if (rig.RopeRibbon != null)
                    rig.DefaultSimpleRibbonEnabled = rig.RopeRibbon.enabled;

                if (rig.RopeLine != null)
                {
                    rig.DefaultRopeLineEnabled = rig.RopeLine.enabled;
                    rig.DefaultUseWorldSpace = rig.RopeLine.useWorldSpace;
                    rig.DefaultPositionCount = rig.RopeLine.positionCount;
                    rig.DefaultStartWidth = rig.RopeLine.startWidth;
                    rig.DefaultEndWidth = rig.RopeLine.endWidth;
                    rig.DefaultStartColor = rig.RopeLine.startColor;
                    rig.DefaultEndColor = rig.RopeLine.endColor;
                }

                JawGutterRigs[ptr] = rig;
                _jawGutterViewErrors = 0;
            }
            catch (Exception ex)
            {
                RecordJawGutterViewError("equip", ex);
            }
        }

        private static void BeforeHeroPlagueWhipViewUnequip(HeroPlagueWhipView __instance)
        {
            if (__instance == null) return;
            try
            {
                var ptr = __instance.Pointer;
                NonJawGutterWhipViews.Remove(ptr);
                if (JawGutterRigs.TryGetValue(ptr, out var rig))
                {
                    RestoreRigToRest(rig);
                    JawGutterRigs.Remove(ptr);
                }
            }
            catch (Exception ex)
            {
                RecordJawGutterViewError("unequip", ex);
            }
        }

        private static void AfterHeroPlagueWhipViewUpdate(HeroPlagueWhipView __instance)
        {
            if (!_enabled || _jawGutterViewDisabled || __instance == null || !_config.EnableJawGutterRestoration)
                return;

            try
            {
                var ptr = __instance.Pointer;
                if (!JawGutterRigs.TryGetValue(ptr, out var rig))
                {
                    if (NonJawGutterWhipViews.Contains(ptr)) return;
                    AfterHeroPlagueWhipViewEquip(__instance);
                    if (!JawGutterRigs.TryGetValue(ptr, out rig)) return;
                }

                var heroView = __instance.HeroView;
                if (heroView == null || !heroView.IsBoundToEntity)
                {
                    if (rig.IsDrivingRig) RestoreRigToRest(rig);
                    return;
                }

                ulong heroRaw = heroView.EntityRef.Raw;
                if (heroRaw == 0UL || !TryGetJawGutterVisualSnapshot(heroRaw, out JawGutterVisualSnapshot snap) ||
                    snap.Phase == HookshotPhase.Idle)
                {
                    if (rig.IsDrivingRig) RestoreRigToRest(rig);
                    return;
                }

                if (snap.ActionGuid != JawGutterPolicy.HookshotActionGuid &&
                    snap.ActionGuid != JawGutterPolicy.ReflectActionGuid)
                {
                    if (rig.IsDrivingRig) RestoreRigToRest(rig);
                    return;
                }

                rig.IsDrivingRig = true;

                // 1. Play corresponding hook/spin animation clip on HeroView.Animator if not already active.
                long desiredClipGuid = snap.ActionGuid == JawGutterPolicy.ReflectActionGuid
                    ? JawGutterPolicy.ShieldSpecialMultiHitAnimGuid
                    : (snap.Phase == HookshotPhase.Outbound ? JawGutterPolicy.CastLassoAnimGuid : JawGutterPolicy.PullBackLassoAnimGuid);

                if (rig.ActiveActionGuid != snap.ActionGuid ||
                    rig.ActiveRequestId != snap.RequestId ||
                    rig.PlayingAnimGuid != desiredClipGuid)
                {
                    rig.ActiveActionGuid = snap.ActionGuid;
                    rig.ActiveRequestId = snap.RequestId;
                    StartJawGutterClip(heroView, rig, desiredClipGuid, (float)snap.ElapsedSec);
                }

                // 2. Drive flying hook head transform & dark iron chain LineRenderer.
                Vector3 origin = rig.OffhandPoint != null
                    ? rig.OffhandPoint.position
                    : (heroView.LeftHandJoint != null ? heroView.LeftHandJoint.position : __instance.transform.position);
                Vector3 hookPos = new((float)snap.HookX, (float)snap.HookY, (float)snap.HookZ);

                if (rig.WeaponRig != null && rig.HookWeaponRig != null &&
                    rig.WeaponRig.Pointer != rig.HookWeaponRig.gameObject.Pointer)
                {
                    rig.WeaponRig.SetActive(false);
                }

                if (rig.HookWeaponRig != null)
                {
                    if (!rig.HookWeaponRig.gameObject.activeSelf)
                        rig.HookWeaponRig.gameObject.SetActive(true);
                    rig.HookWeaponRig.position = hookPos;
                    Vector3 aimDir = hookPos - origin;
                    if (snap.Phase == HookshotPhase.Spinning)
                        aimDir = new Vector3(-MathF.Sin((float)snap.SpinAngleRad), 0f, MathF.Cos((float)snap.SpinAngleRad));
                    if (aimDir.sqrMagnitude > 1e-4f)
                        rig.HookWeaponRig.rotation = Quaternion.LookRotation(aimDir.normalized, Vector3.up);
                }

                if (rig.RopeRibbon != null && rig.RopeRibbon.enabled)
                    rig.RopeRibbon.enabled = false;

                if (rig.RopeLine != null)
                {
                    bool taut = snap.Phase == HookshotPhase.LatchedPull || snap.Phase == HookshotPhase.Spinning;
                    JawGutterPolicy.ComputeRopeRibbonPoints(
                        origin.x, origin.y, origin.z,
                        hookPos.x, hookPos.y, hookPos.z,
                        taut,
                        JawGutterRopeSegments,
                        rig.RopeX, rig.RopeY, rig.RopeZ);

                    for (int i = 0; i < JawGutterRopePointCount; ++i)
                        rig.RopePoints[i] = new Vector3(rig.RopeX[i], rig.RopeY[i], rig.RopeZ[i]);

                    rig.RopeLine.enabled = true;
                    rig.RopeLine.useWorldSpace = true;
                    rig.RopeLine.startWidth = 0.032f;
                    rig.RopeLine.endWidth = 0.024f;
                    Color iron = new(0.24f, 0.21f, 0.19f, 1f);
                    rig.RopeLine.startColor = iron;
                    rig.RopeLine.endColor = iron;
                    rig.RopeLine.positionCount = JawGutterRopePointCount;
                    rig.RopeLine.SetPositions(rig.RopePoints);
                }

                _jawGutterViewErrors = 0;
            }
            catch (Exception ex)
            {
                RecordJawGutterViewError("update", ex);
            }
        }

        private static void StartJawGutterClip(HeroView heroView, JawGutterRigState rig, long clipGuid, float elapsedSec)
        {
            var prev = rig.ActivePlayback;
            rig.ActivePlayback = null;
            rig.PlayingAnimGuid = clipGuid;
            if (prev?.IsScheduledOrPlaying == true)
                prev.RequestStop();

            if (heroView.Animator is not MoonAnimator animator || animator == null || !animator.IsValid)
                return;

            var ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
            if (ctx == null) return;

            var clip = ResolveJawGutterClip(ctx, clipGuid);
            if (clip == null) return;

            float duration = clip.GetDuration();
            if (duration > 0.01f && elapsedSec >= duration) return;

            var source = clip.Cast<IAnimation>();
            var native = animator.GetActiveAnimation(source);
            if (native?.IsScheduledOrPlaying == true)
            {
                rig.ActivePlayback = native;
                return;
            }

            var clipLayer = new Il2CppSystem.Nullable<MoonAnimatorLayerName>();
            var playback = animator.Play(source, JawGutterActionAnimPriority, null, clipLayer, null);
            rig.ActivePlayback = playback;
            if (playback?.IsScheduledOrPlaying == true && elapsedSec > 0f && elapsedSec < duration)
                playback.Time = elapsedSec;
        }

        private static ClipAnimation ResolveJawGutterClip(RuntimeAssetResolutionContext ctx, long clipGuid)
        {
            IntPtr resolverPtr = ctx.Pointer;
            if (_jgClipResolverPtr != resolverPtr)
            {
                JawGutterClipCache.Clear();
                _jgClipResolverPtr = resolverPtr;
            }

            if (JawGutterClipCache.TryGetValue(clipGuid, out var cached) && cached != null)
                return cached;

            if (ctx.TryFindWrapperImpl(new AssetGuid(clipGuid), out var wrapper, true))
            {
                var clip = wrapper?.TryCast<QuantumAnimationDataAsset>()?.SourceAnim;
                if (clip != null)
                {
                    JawGutterClipCache[clipGuid] = clip;
                    return clip;
                }
            }
            return null;
        }

        private static void RestoreRigToRest(JawGutterRigState rig)
        {
            if (rig == null) return;

            rig.IsDrivingRig = false;
            var pb = rig.ActivePlayback;
            rig.ActivePlayback = null;
            rig.ActiveActionGuid = 0;
            rig.ActiveRequestId = 0;
            rig.PlayingAnimGuid = 0;
            if (pb?.IsScheduledOrPlaying == true)
            {
                try { pb.RequestStop(); } catch { }
            }

            if (rig.WeaponRig != null && rig.WeaponRig.activeSelf != rig.DefaultWeaponRigActive)
                rig.WeaponRig.SetActive(rig.DefaultWeaponRigActive);

            if (rig.HookWeaponRig != null)
            {
                if (rig.HookWeaponRig.gameObject.activeSelf != rig.DefaultHookActive)
                    rig.HookWeaponRig.gameObject.SetActive(rig.DefaultHookActive);
                rig.HookWeaponRig.localPosition = rig.DefaultHookLocalPos;
                rig.HookWeaponRig.localRotation = rig.DefaultHookLocalRot;
            }

            if (rig.RopeRibbon != null && rig.RopeRibbon.enabled != rig.DefaultSimpleRibbonEnabled)
                rig.RopeRibbon.enabled = rig.DefaultSimpleRibbonEnabled;

            if (rig.RopeLine != null)
            {
                rig.RopeLine.useWorldSpace = rig.DefaultUseWorldSpace;
                rig.RopeLine.startWidth = rig.DefaultStartWidth;
                rig.RopeLine.endWidth = rig.DefaultEndWidth;
                rig.RopeLine.startColor = rig.DefaultStartColor;
                rig.RopeLine.endColor = rig.DefaultEndColor;
                rig.RopeLine.positionCount = rig.DefaultPositionCount;
                rig.RopeLine.enabled = rig.DefaultRopeLineEnabled;
            }
        }

        internal static void DisposeAllJawGutterRigs(bool resetBreaker = true)
        {
            foreach (var rig in JawGutterRigs.Values)
            {
                try { RestoreRigToRest(rig); } catch { }
            }
            JawGutterRigs.Clear();
            NonJawGutterWhipViews.Clear();
            JawGutterClipCache.Clear();
            _jgClipResolverPtr = IntPtr.Zero;
            if (resetBreaker)
            {
                _jawGutterViewDisabled = false;
                _jawGutterViewErrors = 0;
            }
        }

        private static void RecordJawGutterViewError(string stage, Exception ex)
        {
            if (++_jawGutterViewErrors >= 3)
            {
                _jawGutterViewDisabled = true;
                DisposeAllJawGutterRigs(resetBreaker: false);
                Write("ERROR jawGutter view disabled at " + stage + " after 3 errors: " + ex.Message);
            }
            else
            {
                Write("WARN jawGutter view error at " + stage + ": " + ex.Message);
            }
        }
    }
}
