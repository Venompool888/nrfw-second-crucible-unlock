using System;
using System.Collections.Generic;
using System.Globalization;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Nrfw;
using UnityEngine;
using UnityEngine.Rendering;
using UnityMesh = UnityEngine.Mesh;
using UnityObject = UnityEngine.Object;

namespace NRFWWeapons
{
    public sealed unsafe partial class WeaponsMod
    {
        private const int QuantumActionAnimationPriority = 10;
        private const string FlyingRigContainerName = "NRFW_FlyingBlazingNunchaku";

        private sealed class DualThrowRuneViewRecord
        {
            internal RegisteredDualThrowRune Rune;
            internal HeroRuneDataAsset RuneWrapper;
            internal MeleeAttackDataAsset ActionWrapper;
            internal LocalizedMessage NameMsg;
            internal readonly ViewOwnership Rows = new();
        }

        private sealed class HeroChoreoBoneRig
        {
            internal Transform Spine2;
            internal Transform Spine3;
            internal Transform Spine4;
            internal Transform LeftShoulder;
            internal Transform LeftUpperArm;
            internal Transform LeftForearm;
            internal Transform LeftHand;
            internal Transform RightShoulder;
            internal Transform RightUpperArm;
            internal Transform RightForearm;
            internal Transform RightHand;

            internal bool HasArms =>
                LeftUpperArm != null && LeftForearm != null && LeftHand != null &&
                RightUpperArm != null && RightForearm != null && RightHand != null;
        }

        private sealed class FlyingNunchuckVisualState
        {
            internal ulong OwnerRaw;
            internal int SideSign;
            internal bool VisualBuilt;
            internal bool CountedHandStick;
            internal GameObject VisualHost;
            internal readonly List<MeshRenderer> HiddenPhysicalRenderers = new();

            // 11-part articulated split nunchuck rig (or single fallback mesh node if soft-chain disabled):
            internal bool IsSplitArticulated;
            internal Transform GripTransform;
            internal Transform[] LinkTransforms = Array.Empty<Transform>();
            internal Transform FarHandleTransform;
            internal Transform FallbackSingleTransform;
            internal float GripInnerJointY = -0.245f;
            internal float GripOuterTipY = -0.723f;
            internal float ChainHalfSpan = 0.245f;
            internal float FarHandleLength = 0.48f;
            internal FlyingNunchuckPoseOutput PoseBuffer;
            internal float SpinAngleDeg;

            // Dynamic fire point light + twin blazing fire-ribbon trails on both baton tips:
            internal Light FireLight;
            internal UnityMesh RibbonMeshA;
            internal UnityMesh RibbonMeshB;
            internal MeshRenderer RibbonRendererA;
            internal MeshRenderer RibbonRendererB;
            internal readonly FireRibbonTrailRing RibbonRingA = new();
            internal readonly FireRibbonTrailRing RibbonRingB = new();
            internal readonly FireRibbonGeometryData RibbonGeoA = new();
            internal readonly FireRibbonGeometryData RibbonGeoB = new();
        }

        private static DualThrowRuneViewRecord _dualThrowView;
        private static bool _dualThrowViewFailed;
        private static bool _dualThrowWaitLogged;

        private static readonly Dictionary<IntPtr, ulong> EquippedNunchakuOwnerByView = new();
        private static readonly Dictionary<ulong, HeroWeaponView> EquippedNunchakuByOwner = new();
        private static readonly Dictionary<ulong, int> ActiveRightFlyingByOwner = new();
        private static readonly Dictionary<ulong, int> ActiveLeftFlyingByOwner = new();
        private static readonly Dictionary<ulong, float> RightHiddenDeadlineByOwner = new();
        private static readonly Dictionary<ulong, float> LeftHiddenDeadlineByOwner = new();
        private static readonly Dictionary<ulong, float> RightLastCatchTimeByOwner = new();
        private static readonly Dictionary<ulong, float> LeftLastCatchTimeByOwner = new();
        private static readonly Dictionary<IntPtr, FlyingNunchuckVisualState> ActiveFlyingNunchuckViews = new();

        private static readonly Dictionary<IntPtr, HeroChoreoBoneRig> ChoreoRigByHeroView = new();
        private static readonly Dictionary<IntPtr, PlayerCameraShake> ChoreoShakeByActionView = new();

        private static IntPtr _martialBodyResolver;
        private static ClipAnimation _martialBodyClip;
        private static (IntPtr World, ulong Hero, int Request) _choreoExecution;
        private static IActiveAnimation _choreoPlayback;
        private static int _choreoFirstViewFrame;
        private static float _choreoSmoothTime;
        private static bool _choreoAnimHandled;
        private static bool _choreoRightShakeFired;
        private static bool _choreoLeftShakeFired;
        private static float _lastObservedRightCatchTime = -999f;
        private static float _lastObservedLeftCatchTime = -999f;
        private static bool _choreoDisabled;

        private static Material _cachedFireRibbonMaterial;
        private static MaterialPropertyBlock _flyingFireMpb;
        private static MaterialPropertyBlock _handFireMpb;
        private static bool _shaderIdsInitialized;
        private static int _propGlowColorId;
        private static int _propEmissionColorId;
        private static int _propBaseColorId;
        private static int _propColorId;

        private static void EnsureFireShaderPropertyIds()
        {
            if (_shaderIdsInitialized) return;
            _shaderIdsInitialized = true;
            _propGlowColorId = Shader.PropertyToID("_GlowColor");
            _propEmissionColorId = Shader.PropertyToID("_EmissionColor");
            _propBaseColorId = Shader.PropertyToID("_BaseColor");
            _propColorId = Shader.PropertyToID("_Color");
        }

        private static void VisitDualThrowViews(
            Action<HeroItemDataAsset, Action<Action, Func<bool>, Action>> visit)
        {
            if (_dualThrowView != null && _dualThrowView.Rune?.ViewReady == true && _dualThrowView.RuneWrapper != null)
                visit(_dualThrowView.RuneWrapper, _dualThrowView.Rows.Insert);
        }

        private static void RetireDualThrowViews()
        {
            if (_dualThrowView != null)
            {
                var dv = _dualThrowView;
                _dualThrowView = null;
                if (dv.Rune != null) dv.Rune.ViewReady = false;
                Releases.Retire(dv.Rows, () =>
                {
                    if (dv.RuneWrapper != null) UnityObject.Destroy(dv.RuneWrapper);
                    if (dv.ActionWrapper != null) UnityObject.Destroy(dv.ActionWrapper);
                    if (dv.NameMsg != null) UnityObject.Destroy(dv.NameMsg);
                });
            }
            _dualThrowViewFailed = false;
            _dualThrowWaitLogged = false;
            ResetDualThrowViewState();
        }

        private static void ResetDualThrowViewState()
        {
            foreach (var ptr in new List<IntPtr>(ActiveFlyingNunchuckViews.Keys))
            {
                try { CleanupDualThrowProjectileVisual(ptr, recordCatch: false); }
                catch (Exception e) { ReportError("dual-throw-view-reset", e); }
            }
            ActiveFlyingNunchuckViews.Clear();

            // Restore any hidden hand renderers or temporary hand glow before clearing owner maps.
            foreach (var state in NunchakuWhipStates.Values)
            {
                try
                {
                    SetHandThrowHidden(state?.Right, false);
                    SetHandThrowHidden(state?.Left, false);
                    ApplyHandThrowGlow(state?.Right, null);
                    ApplyHandThrowGlow(state?.Left, null);
                }
                catch { }
            }

            EquippedNunchakuOwnerByView.Clear();
            EquippedNunchakuByOwner.Clear();
            ActiveRightFlyingByOwner.Clear();
            ActiveLeftFlyingByOwner.Clear();
            RightHiddenDeadlineByOwner.Clear();
            LeftHiddenDeadlineByOwner.Clear();
            RightLastCatchTimeByOwner.Clear();
            LeftLastCatchTimeByOwner.Clear();
            ChoreoRigByHeroView.Clear();
            ChoreoShakeByActionView.Clear();

            ResetChoreographyPlayback();
            _martialBodyResolver = IntPtr.Zero;
            _martialBodyClip = null;
            _choreoDisabled = false;

            if (_cachedFireRibbonMaterial != null)
            {
                try { UnityObject.Destroy(_cachedFireRibbonMaterial); } catch { }
                _cachedFireRibbonMaterial = null;
            }
        }

        // ---- 1. Rune & Action Wrapper Registration -------------------------------------------

        private static void PumpDualThrowViews(RuntimeAssetResolutionContext ctx, WeaponSession session)
        {
            var reg = session?.DualThrowRune;
            if (ctx == null || reg == null || _dualThrowView != null || _dualThrowViewFailed)
                return;

            var tmplRuneGuid = MakeGuid(NunchakuDualThrowPolicy.TemplateFireThrowRuneGuid);
            var tmplActGuid = MakeGuid(NunchakuDualThrowPolicy.TemplateFireThrowActionGuid);
            if (!ctx.TryFindWrapperImpl(tmplRuneGuid, out var tmplRuneBase, true) ||
                !ctx.TryFindWrapperImpl(tmplActGuid, out var tmplActBase, true))
            {
                if (!_dualThrowWaitLogged)
                {
                    _dualThrowWaitLogged = true;
                    Write("rune " + NunchakuDualThrowPolicy.RuneKey + " VIEW waiting for Fire Throw wrappers");
                }
                return;
            }

            var runeGuid = MakeGuid(NunchakuDualThrowPolicy.RuneItemGuid);
            var actGuid = MakeGuid(NunchakuDualThrowPolicy.RuneActionGuid);
            if (!Releases.CanInsert(ctx, runeGuid) || !Releases.CanInsert(ctx, actGuid))
                return;

            var rec = new DualThrowRuneViewRecord { Rune = reg };
            try
            {
                var tmplRuneWrapper = tmplRuneBase?.TryCast<HeroRuneDataAsset>()
                    ?? throw new InvalidOperationException("template HeroRuneDataAsset cast failed");
                var tmplActWrapper = tmplActBase?.TryCast<MeleeAttackDataAsset>()
                    ?? throw new InvalidOperationException("template MeleeAttackDataAsset cast failed");

                rec.RuneWrapper = UnityObject.Instantiate(tmplRuneWrapper);
                rec.ActionWrapper = UnityObject.Instantiate(tmplActWrapper);
                if (rec.RuneWrapper == null || rec.ActionWrapper == null)
                    throw new InvalidOperationException("wrapper Instantiate returned null");

                rec.RuneWrapper.AssetGuid = runeGuid;
                rec.RuneWrapper.hideFlags = HideFlags.DontSave;
                rec.RuneWrapper.name = _englishText ? NunchakuDualThrowPolicy.RuneNameEn : NunchakuDualThrowPolicy.RuneNameZh;

                rec.ActionWrapper.AssetGuid = actGuid;
                rec.ActionWrapper.hideFlags = HideFlags.DontSave;
                rec.ActionWrapper.name = "NRFW_Action_" + NunchakuDualThrowPolicy.RuneKey;

                rec.NameMsg = CloneDualThrowRuneNameMsg(ctx, tmplRuneWrapper);
                if (rec.NameMsg != null)
                    rec.RuneWrapper.ItemNameMsg = rec.NameMsg;

                var sprite = LoadEmbeddedIcon(
                    NunchakuDualThrowPolicy.RuneItemGuid,
                    NunchakuDualThrowPolicy.RuneIconResourceName,
                    "rune " + NunchakuDualThrowPolicy.RuneKey);
                if (sprite != null)
                {
                    rec.RuneWrapper.ItemIcon = sprite;
                    rec.RuneWrapper.ItemTexture = sprite;
                    rec.ActionWrapper.Icon = sprite;
                }

                if (_session != session || Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    UnityObject.Destroy(rec.RuneWrapper);
                    UnityObject.Destroy(rec.ActionWrapper);
                    if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                    return;
                }

                ResolverViews.Insert(rec.Rows, ctx, runeGuid, reg.Item, rec.RuneWrapper);
                ResolverViews.Insert(rec.Rows, ctx, actGuid, reg.Action, rec.ActionWrapper);

                VerifyDualThrowWrapper(ctx, runeGuid, rec.RuneWrapper, reg.Item);
                VerifyDualThrowWrapper(ctx, actGuid, rec.ActionWrapper, reg.Action);

                _dualThrowView = rec;
                reg.ViewReady = true;
                Write("rune " + NunchakuDualThrowPolicy.RuneKey + " VIEW READY icon=" + (sprite != null));
            }
            catch (Exception e)
            {
                _dualThrowViewFailed = true;
                Write("rune " + NunchakuDualThrowPolicy.RuneKey + " VIEW NOT READY: " + e.GetType().Name + ": " + e.Message);
                Releases.Retire(rec.Rows, () =>
                {
                    if (rec.RuneWrapper != null) UnityObject.Destroy(rec.RuneWrapper);
                    if (rec.ActionWrapper != null) UnityObject.Destroy(rec.ActionWrapper);
                    if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                });
            }
        }

        private static LocalizedMessage CloneDualThrowRuneNameMsg(RuntimeAssetResolutionContext ctx, HeroRuneDataAsset tmplRune)
        {
            LocalizedMessage donor = tmplRune.ItemNameMsg;
            if (donor == null && ctx.TryFindWrapperImpl(MakeGuid(NunchakuDualThrowPolicy.TomeOfHealingGuid), out var tomeBase, true))
                donor = tomeBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg;
            if (donor == null) return null;

            var msg = UnityObject.Instantiate(donor);
            if (msg == null) return null;
            msg.hideFlags = HideFlags.DontSave;
            string en = NunchakuDualThrowPolicy.RuneNameEn;
            string zh = _englishText ? en : NunchakuDualThrowPolicy.RuneNameZh;
            msg.Id = "nrfw.weapons." + NunchakuDualThrowPolicy.RuneKey + ".Name";
            msg.English = en;
            msg.SimplifiedChinese = zh;
            msg.TraditionalChinese = zh;
            msg.French = en;
            msg.Italian = en;
            msg.German = en;
            msg.Spanish = en;
            msg.BrazilianPortuguese = en;
            msg.Korean = en;
            msg.Russian = en;
            msg.Japanese = en;
            msg.Polish = en;
            return msg;
        }

        private static void VerifyDualThrowWrapper(RuntimeAssetResolutionContext ctx, AssetGuid guid, AssetBase wrapper, AssetObject asset)
        {
            if (!ctx.TryFindWrapperImpl(guid, out var found, false) || found?.Pointer != wrapper.Pointer ||
                found.AssetGuid.Value != guid.Value ||
                !ctx.m_assetByGuid.TryGetValue(guid, out var data) || data?.Pointer != asset.Pointer ||
                found.AssetObject?.Pointer != asset.Pointer)
                throw new InvalidOperationException("wrapper readback verification failed for " + HexId(guid.Value));
        }

        // ---- 2. Equipped Nunchaku Owner Tracking & Per-Hand Airborne Visibility --------------

        private static ulong RegisterDualThrowHeroWeaponView(HeroWeaponView view)
        {
            if (view == null || view.Pointer == IntPtr.Zero) return 0;
            var heroView = view.HeroView;
            if (heroView == null) return 0;
            var heroEntity = heroView.EntityRef;
            if (!heroEntity.IsValid) return 0;

            ulong ownerRaw = heroEntity.Raw;
            EquippedNunchakuOwnerByView[view.Pointer] = ownerRaw;
            EquippedNunchakuByOwner[ownerRaw] = view;
            return ownerRaw;
        }

        private static void UnregisterDualThrowHeroWeaponView(HeroWeaponView view)
        {
            if (view == null || view.Pointer == IntPtr.Zero) return;
            IntPtr ptr = view.Pointer;
            if (EquippedNunchakuOwnerByView.Remove(ptr, out ulong ownerRaw))
            {
                if (EquippedNunchakuByOwner.TryGetValue(ownerRaw, out var cur) && cur != null && cur.Pointer == ptr)
                    EquippedNunchakuByOwner.Remove(ownerRaw);
            }
            if (NunchakuWhipStates.TryGetValue(ptr, out var state) && state != null)
            {
                SetHandThrowHidden(state.Right, false);
                SetHandThrowHidden(state.Left, false);
                ApplyHandThrowGlow(state.Right, null);
                ApplyHandThrowGlow(state.Left, null);
            }
        }

        private static void SyncDualThrowHandVisibility(HeroWeaponView view, NunchakuViewWhipState state)
        {
            if (view == null || state == null) return;
            ulong ownerRaw = view.HeroView?.EntityRef.Raw ?? 0UL;
            if (ownerRaw == 0) return;

            float now = Time.unscaledTime;

            bool hideRight = false;
            if (RightHiddenDeadlineByOwner.TryGetValue(ownerRaw, out float rDeadline))
            {
                if (now > rDeadline)
                {
                    RightHiddenDeadlineByOwner.Remove(ownerRaw);
                    ActiveRightFlyingByOwner.Remove(ownerRaw);
                }
                else
                {
                    hideRight = ActiveRightFlyingByOwner.TryGetValue(ownerRaw, out int rc) && rc > 0;
                }
            }

            bool hideLeft = false;
            if (LeftHiddenDeadlineByOwner.TryGetValue(ownerRaw, out float lDeadline))
            {
                if (now > lDeadline)
                {
                    LeftHiddenDeadlineByOwner.Remove(ownerRaw);
                    ActiveLeftFlyingByOwner.Remove(ownerRaw);
                }
                else
                {
                    hideLeft = ActiveLeftFlyingByOwner.TryGetValue(ownerRaw, out int lc) && lc > 0;
                }
            }

            SetHandThrowHidden(state.Right, hideRight);
            SetHandThrowHidden(state.Left, hideLeft);
        }

        // ---- 3. Main-Thread Dual-Arm + Torso Martial Choreography (OnLateUpdate) -------------

        private static void LateUpdateDualThrowChoreography()
        {
            if (!_enableNunchakuFireThrowRune || _choreoDisabled) return;
            try
            {
                var view = ViewFrame.Active;
                var frame = view != null && !view.IsDisposed ? view.GetQtn() : null;
                var players = frame != null ? view.Players.Item2 : null;
                if (players == null || !players.TryGetBoundHeroEntity(out EntityRef hero) || !hero.IsValid)
                {
                    ClearHeroHandGlowIfAny(0UL);
                    ResetChoreographyPlayback();
                    _martialBodyResolver = IntPtr.Zero;
                    _martialBodyClip = null;
                    return;
                }

                // Preload base martial footwork clip on the main thread so the very first cast starts cleanly at t=0.
                var ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                IntPtr resolverPtr = ctx?.Pointer ?? IntPtr.Zero;
                if (_martialBodyResolver != resolverPtr)
                {
                    ResetChoreographyPlayback();
                    _martialBodyResolver = resolverPtr;
                    _martialBodyClip = null;
                }
                if (_martialBodyClip == null && ctx != null &&
                    ctx.TryFindWrapperImpl(MakeGuid(NunchakuDualThrowPolicy.BaseMartialBodyAnimGuid), out var animWrap, true))
                {
                    _martialBodyClip = animWrap?.TryCast<QuantumAnimationDataAsset>()?.SourceAnim;
                }

                EnsureDualThrowComponentIndices();
                if (_dtActionIdx <= 0 || !frame.Has(hero, _dtActionIdx))
                {
                    ClearHeroHandGlowIfAny(hero.Raw);
                    ResetChoreographyPlayback();
                    return;
                }

                var actions = (ActionComponent*)frame.GetPointer(hero, _dtActionIdx);
                long activeActionGuid = actions == null ? 0L : actions->ActionLayerData.Id.Value;
                if (activeActionGuid != NunchakuDualThrowPolicy.RuneActionGuid)
                {
                    ClearHeroHandGlowIfAny(hero.Raw);
                    ResetChoreographyPlayback();
                    return;
                }

                int request = ((int*)&actions->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
                var execution = (frame.Context.Pointer, hero.Raw, request);
                var previousPlayback = _choreoPlayback;

                var actionData = actions->GetData(frame, ActionComponent.ActionLayer);
                if (actionData == null || actionData.Guid.Value != activeActionGuid)
                    return;

                float qtnElapsed = System.Math.Max(0f, (float)(actionData.GetCurrentTimelineTime(frame, hero).RawValue / (double)NunchakuDualThrowPolicy.RawFpOne));
                float nowUnscaled = Time.unscaledTime;

                if (_choreoExecution != execution)
                {
                    ResetChoreographyPlayback();
                    _choreoExecution = execution;
                    _choreoFirstViewFrame = Time.frameCount;
                    _choreoSmoothTime = qtnElapsed;
                    _lastObservedRightCatchTime = RightLastCatchTimeByOwner.TryGetValue(hero.Raw, out float pr) ? pr : -999f;
                    _lastObservedLeftCatchTime = LeftLastCatchTimeByOwner.TryGetValue(hero.Raw, out float pl) ? pl : -999f;
                }
                else
                {
                    float dt = Time.deltaTime;
                    if (float.IsFinite(dt) && dt > 0f && dt < 0.1f)
                        _choreoSmoothTime += dt;
                    if (MathF.Abs(_choreoSmoothTime - qtnElapsed) > 0.045f)
                        _choreoSmoothTime = _choreoSmoothTime + (qtnElapsed - _choreoSmoothTime) * 0.35f;
                }

                if (!players.TryGetLocalPlayerRef(out PlayerRef player) ||
                    !players.TryGetHeroView(player, out HeroView heroView) || heroView == null ||
                    !heroView.IsBoundToEntity || heroView.EntityRef.Raw != hero.Raw)
                    return;

                // Ensure base martial footwork animation plays on MoonAnimator (fallback when ActionView hasn't started it).
                TryEnsureBaseMartialAnimation(heroView, previousPlayback, qtnElapsed, request);

                // Resolve & cache upper-body skeletal joints once per HeroView instance.
                var boneRig = GetOrResolveHeroChoreoRig(heroView);
                if (boneRig == null || !boneRig.HasArms)
                    return;

                bool rightAirborne = ActiveRightFlyingByOwner.TryGetValue(hero.Raw, out int rCount) && rCount > 0;
                bool leftAirborne = ActiveLeftFlyingByOwner.TryGetValue(hero.Raw, out int lCount) && lCount > 0;

                float rCatchTime = RightLastCatchTimeByOwner.TryGetValue(hero.Raw, out float rt) ? rt : -999f;
                float lCatchTime = LeftLastCatchTimeByOwner.TryGetValue(hero.Raw, out float lt) ? lt : -999f;
                float rCatchAge = rCatchTime > _lastObservedRightCatchTime ? System.Math.Max(0f, nowUnscaled - rCatchTime) : -1f;
                float lCatchAge = lCatchTime > _lastObservedLeftCatchTime ? System.Math.Max(0f, nowUnscaled - lCatchTime) : -1f;

                var pose = NunchakuDualThrowPolicy.EvaluateChoreography(
                    _choreoSmoothTime,
                    (float)NunchakuDualThrowPolicy.TotalDurationSeconds,
                    rightAirborne,
                    leftAirborne,
                    rCatchAge,
                    lCatchAge);

                if (pose.BlendWeight > 1e-4f)
                {
                    ApplyEulerDelta(boneRig.Spine2, pose.Spine2);
                    ApplyEulerDelta(boneRig.Spine3, pose.Spine3);
                    ApplyEulerDelta(boneRig.Spine4, pose.Spine4);

                    ApplyEulerDelta(boneRig.LeftShoulder, pose.LeftShoulder);
                    ApplyEulerDelta(boneRig.LeftUpperArm, pose.LeftUpperArm);
                    ApplyEulerDelta(boneRig.LeftForearm, pose.LeftForearm);
                    ApplyEulerDelta(boneRig.LeftHand, pose.LeftHand);

                    ApplyEulerDelta(boneRig.RightShoulder, pose.RightShoulder);
                    ApplyEulerDelta(boneRig.RightUpperArm, pose.RightUpperArm);
                    ApplyEulerDelta(boneRig.RightForearm, pose.RightForearm);
                    ApplyEulerDelta(boneRig.RightHand, pose.RightHand);
                }

                // Pulse fiery ember glow on held nunchucks during windup & catch flourish, and fire camera-shake cues.
                UpdateHeroInHandFireGlow(hero.Raw, pose.HandGlowIntensity, rightAirborne, leftAirborne);
                TriggerDualThrowFeedbackCues(heroView, _choreoSmoothTime, rCatchAge, lCatchAge);
            }
            catch (Exception e)
            {
                _choreoDisabled = true;
                try { ResetChoreographyPlayback(); } catch { }
                ReportError("dual-throw-choreo", e);
            }
        }

        private static void TryEnsureBaseMartialAnimation(
            HeroView heroView,
            IActiveAnimation previousPlayback,
            float elapsed,
            int request)
        {
            if (_choreoAnimHandled || _martialBodyClip == null)
                return;
            if (heroView.Animator is not MoonAnimator animator || animator == null || !animator.IsValid)
                return;

            var source = _martialBodyClip.Cast<IAnimation>();
            var active = animator.GetActiveAnimation(source);
            if (active?.IsScheduledOrPlaying == true && active.Pointer != previousPlayback?.Pointer)
            {
                _choreoAnimHandled = true;
                return;
            }

            var actionRef = new AssetRefActionData { Id = MakeGuid(NunchakuDualThrowPolicy.RuneActionGuid) };
            bool nativeView = heroView.HasViewForAction(actionRef);
            bool pendingView = heroView.HasPendingInstantiationRequest(actionRef.Id);
            if ((nativeView || pendingView) && _choreoFirstViewFrame == Time.frameCount)
                return;

            float clipDur = _martialBodyClip.GetDuration();
            if (clipDur > 0.1f && elapsed >= clipDur)
            {
                _choreoAnimHandled = true;
                return;
            }

            var clipLayer = new Il2CppSystem.Nullable<MoonAnimatorLayerName>();
            _choreoPlayback = animator.Play(source, QuantumActionAnimationPriority, null, clipLayer, null);
            _choreoAnimHandled = true;
            if (_choreoPlayback?.IsScheduledOrPlaying == true)
            {
                _choreoPlayback.Time = elapsed;
                Write("dual-throw base anim START request=" + request +
                      " elapsed=" + elapsed.ToString("0.000", CultureInfo.InvariantCulture));
            }
        }

        private static void ResetChoreographyPlayback()
        {
            var pb = _choreoPlayback;
            _choreoPlayback = null;
            _choreoAnimHandled = false;
            _choreoExecution = default;
            _choreoSmoothTime = 0f;
            _choreoRightShakeFired = false;
            _choreoLeftShakeFired = false;
            if (pb?.IsScheduledOrPlaying == true)
            {
                try { pb.RequestStop(); } catch { }
            }
        }

        private static void ApplyEulerDelta(Transform joint, EulerDelta delta)
        {
            if (joint == null) return;
            if (MathF.Abs(delta.PitchX) < 1e-3f && MathF.Abs(delta.YawY) < 1e-3f && MathF.Abs(delta.RollZ) < 1e-3f)
                return;
            joint.localRotation = joint.localRotation * Quaternion.Euler(delta.PitchX, delta.YawY, delta.RollZ);
        }

        private static HeroChoreoBoneRig GetOrResolveHeroChoreoRig(HeroView heroView)
        {
            if (heroView == null || heroView.Pointer == IntPtr.Zero) return null;
            if (ChoreoRigByHeroView.TryGetValue(heroView.Pointer, out var cached) && cached != null && cached.HasArms)
                return cached;

            if (ChoreoRigByHeroView.Count >= 16)
                ChoreoRigByHeroView.Clear();

            var root = heroView.transform;
            if (root == null) return null;

            var rig = new HeroChoreoBoneRig();
            ScanBonesRecursive(root, rig, depth: 0);
            if (rig.HasArms)
                ChoreoRigByHeroView[heroView.Pointer] = rig;
            return rig;
        }

        private static void ScanBonesRecursive(Transform current, HeroChoreoBoneRig rig, int depth)
        {
            if (current == null || depth > 24) return;
            string n = current.name;
            if (!string.IsNullOrEmpty(n))
            {
                switch (n)
                {
                    case "spineC1_mainJoint2_JNT": rig.Spine2 = current; break;
                    case "spineC1_mainJoint3_JNT": rig.Spine3 = current; break;
                    case "spineC1_mainJoint4_JNT": rig.Spine4 = current; break;
                    case "shoulderL1_base2_JNT": rig.LeftShoulder = current; break;
                    case "armL1_mainJoint1_JNT": rig.LeftUpperArm = current; break;
                    case "armL1_mainJoint2_JNT": rig.LeftForearm = current; break;
                    case "armL1_mainJoint3_JNT": rig.LeftHand = current; break;
                    case "shoulderR1_base2_JNT": rig.RightShoulder = current; break;
                    case "armR1_mainJoint1_JNT": rig.RightUpperArm = current; break;
                    case "armR1_mainJoint2_JNT": rig.RightForearm = current; break;
                    case "armR1_mainJoint3_JNT": rig.RightHand = current; break;
                }
            }

            int childCount = current.childCount;
            for (int i = 0; i < childCount; ++i)
                ScanBonesRecursive(current.GetChild(i), rig, depth + 1);
        }

        private static void UpdateHeroInHandFireGlow(ulong ownerRaw, float glowIntensity, bool rightAirborne, bool leftAirborne)
        {
            if (ownerRaw == 0 || !EquippedNunchakuByOwner.TryGetValue(ownerRaw, out var wView) || wView == null)
                return;
            if (!NunchakuWhipStates.TryGetValue(wView.Pointer, out var state) || state == null)
                return;

            if (glowIntensity <= 0.02f)
            {
                ApplyHandThrowGlow(state.Right, null);
                ApplyHandThrowGlow(state.Left, null);
                return;
            }

            EnsureFireShaderPropertyIds();
            _handFireMpb ??= new MaterialPropertyBlock();
            _handFireMpb.Clear();
            var glowCol = new Color(2.6f * glowIntensity, 0.85f * glowIntensity, 0.14f * glowIntensity, 1.0f);
            var tintCol = new Color(1.0f + 0.35f * glowIntensity, 1.0f - 0.12f * glowIntensity, 1.0f - 0.30f * glowIntensity, 1.0f);
            _handFireMpb.SetColor(_propGlowColorId, glowCol);
            _handFireMpb.SetColor(_propEmissionColorId, glowCol);
            _handFireMpb.SetColor(_propBaseColorId, tintCol);
            _handFireMpb.SetColor(_propColorId, tintCol);

            ApplyHandThrowGlow(state.Right, rightAirborne ? null : _handFireMpb);
            ApplyHandThrowGlow(state.Left, leftAirborne ? null : _handFireMpb);
        }

        private static void ClearHeroHandGlowIfAny(ulong ownerRaw)
        {
            if (ownerRaw != 0 && EquippedNunchakuByOwner.TryGetValue(ownerRaw, out var wView) && wView != null &&
                NunchakuWhipStates.TryGetValue(wView.Pointer, out var state) && state != null)
            {
                ApplyHandThrowGlow(state.Right, null);
                ApplyHandThrowGlow(state.Left, null);
            }
        }

        private static void TriggerDualThrowFeedbackCues(
            HeroView heroView,
            float smoothTime,
            float rCatchAge,
            float lCatchAge)
        {
            if (!_choreoRightShakeFired && smoothTime >= 0.33f)
            {
                _choreoRightShakeFired = true;
                PulseActionCameraShake(heroView, 0.28f);
            }
            if (!_choreoLeftShakeFired && smoothTime >= 0.37f)
            {
                _choreoLeftShakeFired = true;
                PulseActionCameraShake(heroView, 0.32f);
            }
            if (rCatchAge >= 0f && rCatchAge < 0.03f)
            {
                _lastObservedRightCatchTime = Time.unscaledTime;
                PulseActionCameraShake(heroView, 0.18f);
            }
            if (lCatchAge >= 0f && lCatchAge < 0.03f)
            {
                _lastObservedLeftCatchTime = Time.unscaledTime;
                PulseActionCameraShake(heroView, 0.20f);
            }
        }

        private static void PulseActionCameraShake(HeroView heroView, float strength)
        {
            var actionView = heroView?.CurrentActionLayerActionView;
            if (actionView == null || actionView.Pointer == IntPtr.Zero) return;

            if (!ChoreoShakeByActionView.TryGetValue(actionView.Pointer, out var shake))
            {
                if (ChoreoShakeByActionView.Count >= 32) ChoreoShakeByActionView.Clear();
                var go = actionView.gameObject;
                shake = go == null
                    ? null
                    : go.GetComponentInChildren(Il2CppType.Of<PlayerCameraShake>(), true)?.TryCast<PlayerCameraShake>();
                ChoreoShakeByActionView[actionView.Pointer] = shake;
            }
            if (shake != null)
            {
                shake.Strength = strength;
                shake.SetCurrentShakeTime(0f);
                shake.OnStartPlayback();
            }
        }

        // ---- 4. Airborne 11-Part Blazing Nunchucks + Twin Fire-Ribbon Trails -----------------

        private static void AfterDualThrowProjectileBound(ProjectileView __instance, Frame __0, EntityRef __1)
        {
            try
            {
                if (__instance == null) return;
                CleanupDualThrowProjectileVisual(__instance.Pointer, recordCatch: false);
                if (!_enabled || __0 == null || !__1.IsValid) return;

                EnsureDualThrowComponentIndices();
                if (_dtProjectileIdx <= 0 || !__0.Has(__1, _dtProjectileIdx)) return;

                var proj = (ProjectileComponent*)__0.GetPointer(__1, _dtProjectileIdx);
                if (proj == null) return;
                long dataGuid = proj->Data.Id.Value;
                if (!NunchakuDualThrowPolicy.IsDualThrowProjectileGuid(dataGuid))
                    return;

                ActiveFlyingNunchuckViews[__instance.Pointer] = new FlyingNunchuckVisualState
                {
                    OwnerRaw = proj->InstigatorRef.Raw,
                    SideSign = NunchakuDualThrowPolicy.GetProjectileSideSign(dataGuid),
                };
            }
            catch (Exception e)
            {
                ReportError("dual-proj-bound", e);
            }
        }

        private static void AfterDualThrowProjectileReleased(ProjectileView __instance)
        {
            try
            {
                if (__instance == null) return;
                if (ActiveFlyingNunchuckViews.TryGetValue(__instance.Pointer, out var state) && !state.VisualBuilt)
                    AttachFlyingBlazingNunchuckVisual(__instance, state);
            }
            catch (Exception e)
            {
                ReportError("dual-proj-release", e);
            }
        }

        private static void AfterDualThrowProjectileUpdate(
            ProjectileView __instance,
            ViewFrame __0,
            Frame __1,
            EntityRef __2,
            float __3)
        {
            try
            {
                if (__instance == null) return;
                if (!ActiveFlyingNunchuckViews.TryGetValue(__instance.Pointer, out var state))
                    return;
                if (!state.VisualBuilt && __instance.IsReleased)
                    AttachFlyingBlazingNunchuckVisual(__instance, state);

                var host = state.VisualHost;
                if (host == null) return;
                Transform hostTf = host.transform;
                if (hostTf == null) return;

                float dt = float.IsFinite(__3) && __3 > 0f && __3 < 0.2f ? __3 : 0.016f;
                state.SpinAngleDeg = (state.SpinAngleDeg + dt * NunchakuDualThrowPolicy.FlyingSpinDegPerSec) % 360f;

                float stateTimeSec = 0f;
                float turnTimeSec = (float)NunchakuDualThrowPolicy.OutboundTurnSeconds;
                if (__1 != null && __2.IsValid && _dtProjectileIdx > 0 && __1.Has(__2, _dtProjectileIdx))
                {
                    var proj = (ProjectileComponent*)__1.GetPointer(__2, _dtProjectileIdx);
                    if (proj != null)
                        stateTimeSec = (float)(proj->StateTime.RawValue / (double)NunchakuDualThrowPolicy.RawFpOne);
                    if (DualSimStates.TryGetValue(__2.Raw, out var simState) && simState != null)
                        turnTimeSec = (float)(simState.TurnTimeRaw / (double)NunchakuDualThrowPolicy.RawFpOne);
                }

                float apexFlex = NunchakuDualThrowPolicy.EvaluateApexTurnFlexFactor(stateTimeSec, turnTimeSec);
                state.PoseBuffer ??= new FlyingNunchuckPoseOutput(state.LinkTransforms.Length);
                NunchakuDualThrowPolicy.ComputeFlyingNunchuckPose(
                    state.SpinAngleDeg,
                    state.SideSign,
                    apexFlex,
                    state.GripInnerJointY,
                    state.GripOuterTipY,
                    state.ChainHalfSpan,
                    state.FarHandleLength,
                    state.PoseBuffer);

                if (state.IsSplitArticulated)
                {
                    if (state.GripTransform != null)
                    {
                        state.GripTransform.localPosition = ToUnityVec3(state.PoseBuffer.GripLocalPos);
                        state.GripTransform.localRotation = ToUnityQuat(state.PoseBuffer.GripLocalRot);
                    }
                    for (int i = 0; i < state.LinkTransforms.Length; ++i)
                    {
                        var lt = state.LinkTransforms[i];
                        if (lt == null) continue;
                        lt.localPosition = ToUnityVec3(state.PoseBuffer.LinkLocalPos[i]);
                        lt.localRotation = ToUnityQuat(state.PoseBuffer.LinkLocalRot[i]);
                    }
                    if (state.FarHandleTransform != null)
                    {
                        state.FarHandleTransform.localPosition = ToUnityVec3(state.PoseBuffer.FarLocalPos);
                        state.FarHandleTransform.localRotation = ToUnityQuat(state.PoseBuffer.FarLocalRot);
                    }
                }
                else if (state.FallbackSingleTransform != null)
                {
                    state.FallbackSingleTransform.localRotation = ToUnityQuat(state.PoseBuffer.SpinFrameRot);
                }

                // Organic firelight flicker:
                float now = Time.unscaledTime;
                if (state.FireLight != null)
                {
                    float flicker = 2.45f + 0.55f * MathF.Sin(now * 43f + state.SideSign * 1.7f);
                    state.FireLight.intensity = flicker;
                }

                // Update twin blazing fire-ribbon trails from both outer baton tips in world space!
                Vector3 hostWorldPos = hostTf.position;
                Vector3 spinNormalWorld = hostTf.TransformDirection(ToUnityQuat(state.PoseBuffer.SpinFrameRot) * Vector3.up);
                ChainVec3 widthAxis = ToChainVec3(spinNormalWorld);
                ChainVec3 tipAWorld = ToChainVec3(hostTf.TransformPoint(ToUnityVec3(state.PoseBuffer.TipALocalPos)));
                ChainVec3 tipBWorld = ToChainVec3(hostTf.TransformPoint(ToUnityVec3(state.PoseBuffer.TipBLocalPos)));
                ChainVec3 originWorld = ToChainVec3(hostWorldPos);

                state.RibbonRingA.PushSample(tipAWorld, widthAxis, now);
                state.RibbonRingB.PushSample(tipBWorld, widthAxis, now);

                UpdateFireRibbonMesh(state.RibbonRingA, state.RibbonGeoA, state.RibbonMeshA, state.RibbonRendererA, originWorld, now);
                UpdateFireRibbonMesh(state.RibbonRingB, state.RibbonGeoB, state.RibbonMeshB, state.RibbonRendererB, originWorld, now);
            }
            catch (Exception e)
            {
                ReportError("dual-proj-update", e);
            }
        }

        private static void BeforeDualThrowProjectileCleanup(ProjectileView __instance)
        {
            try
            {
                if (__instance != null)
                    CleanupDualThrowProjectileVisual(__instance.Pointer, recordCatch: true);
            }
            catch (Exception e)
            {
                ReportError("dual-proj-cleanup", e);
            }
        }

        private static void AttachFlyingBlazingNunchuckVisual(ProjectileView view, FlyingNunchuckVisualState state)
        {
            state.VisualBuilt = true;
            if (state.OwnerRaw == 0 || !EquippedNunchakuByOwner.TryGetValue(state.OwnerRaw, out var weaponView) || weaponView == null)
                return;

            Transform srcHandRoot = state.SideSign < 0
                ? weaponView.LeftHandWeapon?.Transform
                : weaponView.RightHandWeapon?.Transform;
            if (srcHandRoot == null)
                srcHandRoot = weaponView.RightHandWeapon?.Transform ?? weaponView.LeftHandWeapon?.Transform;
            if (srcHandRoot == null)
                return;

            var meshFilterType = Il2CppType.Of<MeshFilter>();
            var meshRendererType = Il2CppType.Of<MeshRenderer>();

            // Locate source nunchaku mesh & shared materials from weaponRigRight / weaponRigLeft.
            Transform srcRig = srcHandRoot.Find(state.SideSign < 0 ? "weaponRigLeft" : "weaponRigRight")
                               ?? srcHandRoot.Find("weaponRigRight")
                               ?? srcHandRoot.Find("weaponRigLeft");

            UnityMesh primaryMesh = null;
            Il2CppReferenceArray<Material> primaryMats = null;
            ShadowCastingMode shadowMode = ShadowCastingMode.On;
            uint renderLayerMask = 1u;
            int weaponLayer = srcHandRoot.gameObject.layer;

            if (srcRig != null)
            {
                var mf = srcRig.gameObject.GetComponent(meshFilterType)?.TryCast<MeshFilter>();
                var mr = srcRig.gameObject.GetComponent(meshRendererType)?.TryCast<MeshRenderer>();
                if (mf != null && mf.sharedMesh != null && mr != null)
                {
                    primaryMesh = mf.sharedMesh;
                    primaryMats = mr.sharedMaterials;
                    shadowMode = mr.shadowCastingMode;
                    renderLayerMask = mr.renderingLayerMaskExt;
                    weaponLayer = srcRig.gameObject.layer;
                }
            }

            if (primaryMesh == null)
            {
                var filters = srcHandRoot.gameObject.GetComponentsInChildren(meshFilterType, true);
                if (filters != null)
                {
                    for (int i = 0; i < filters.Length; ++i)
                    {
                        var mf = filters[i]?.TryCast<MeshFilter>();
                        if (mf == null || mf.sharedMesh == null) continue;
                        var mr = mf.gameObject.GetComponent(meshRendererType)?.TryCast<MeshRenderer>();
                        if (mr == null) continue;
                        primaryMesh = mf.sharedMesh;
                        primaryMats = mr.sharedMaterials;
                        shadowMode = mr.shadowCastingMode;
                        renderLayerMask = mr.renderingLayerMaskExt;
                        weaponLayer = mf.gameObject.layer;
                        break;
                    }
                }
            }
            if (primaryMesh == null) return;

            // Hide default throwAxe physical meshes while preserving its native particle emitters & trails!
            var pm = view.PhysicalModel;
            if (pm != null)
            {
                var pmRenderers = pm.GetComponentsInChildren(meshRendererType, true);
                if (pmRenderers != null)
                {
                    for (int i = 0; i < pmRenderers.Length; ++i)
                    {
                        var r = pmRenderers[i]?.TryCast<MeshRenderer>();
                        if (r != null && r.enabled)
                        {
                            r.enabled = false;
                            state.HiddenPhysicalRenderers.Add(r);
                        }
                    }
                }
            }

            var hostGo = new GameObject(FlyingRigContainerName) { hideFlags = HideFlags.DontSave, layer = weaponLayer };
            state.VisualHost = hostGo;
            Transform hostTf = hostGo.transform;
            hostTf.SetParent(view.transform);
            hostTf.localPosition = Vector3.zero;
            hostTf.localRotation = Quaternion.identity;
            hostTf.localScale = Vector3.one;

            EnsureFireShaderPropertyIds();
            _flyingFireMpb ??= BuildFlyingBlazingPropertyBlock();

            var splitSet = _nunchakuSoftChain ? TryGetOrCreateSplitMeshSet(primaryMesh) : null;
            if (splitSet != null && splitSet.GripMesh != null && splitSet.FarHandleMesh != null && splitSet.LinkMeshes.Length > 0)
            {
                state.IsSplitArticulated = true;
                state.GripInnerJointY = splitSet.Spec.JointRestY.Length > 0
                    ? splitSet.Spec.JointRestY[0]
                    : NunchakuChainPolicy.GripAnchorY;
                var gripBounds = splitSet.GripMesh.bounds;
                state.GripOuterTipY = gripBounds.min.y;
                float totalChainLen = 0f;
                for (int i = 0; i < splitSet.LinkMeshes.Length && i < splitSet.Spec.SegmentLengths.Length; ++i)
                    totalChainLen += splitSet.Spec.SegmentLengths[i];
                state.ChainHalfSpan = totalChainLen > 0.1f ? totalChainLen * 0.55f : 0.245f;
                state.FarHandleLength = splitSet.Spec.SegmentLengths.Length > splitSet.LinkMeshes.Length
                    ? splitSet.Spec.SegmentLengths[splitSet.LinkMeshes.Length]
                    : 0.48f;

                state.GripTransform = CreateSoftChainPartObject(
                    hostTf, "Grip", splitSet.GripMesh, primaryMats, shadowMode, renderLayerMask, weaponLayer,
                    meshFilterType, meshRendererType, out var gripMr);
                gripMr.SetPropertyBlock(_flyingFireMpb);

                state.LinkTransforms = new Transform[splitSet.LinkMeshes.Length];
                for (int i = 0; i < splitSet.LinkMeshes.Length; ++i)
                {
                    state.LinkTransforms[i] = CreateSoftChainPartObject(
                        hostTf, "Link_" + i, splitSet.LinkMeshes[i], primaryMats, shadowMode, renderLayerMask, weaponLayer,
                        meshFilterType, meshRendererType, out var linkMr);
                    linkMr.SetPropertyBlock(_flyingFireMpb);
                }

                state.FarHandleTransform = CreateSoftChainPartObject(
                    hostTf, "FarHandle", splitSet.FarHandleMesh, primaryMats, shadowMode, renderLayerMask, weaponLayer,
                    meshFilterType, meshRendererType, out var farMr);
                farMr.SetPropertyBlock(_flyingFireMpb);
                state.PoseBuffer = new FlyingNunchuckPoseOutput(state.LinkTransforms.Length);
            }
            else
            {
                state.IsSplitArticulated = false;
                var singleTf = CreateSoftChainPartObject(
                    hostTf, "SingleNunchaku", primaryMesh, primaryMats, shadowMode, renderLayerMask, weaponLayer,
                    meshFilterType, meshRendererType, out var singleMr);
                singleTf.localRotation = Quaternion.Euler(90f, 0f, 0f);
                singleMr.SetPropertyBlock(_flyingFireMpb);
                state.FallbackSingleTransform = singleTf;
                state.PoseBuffer = new FlyingNunchuckPoseOutput(0);
            }

            // Attach warm blazing dynamic point light:
            var lightGo = new GameObject("FireLight") { hideFlags = HideFlags.DontSave, layer = weaponLayer };
            lightGo.transform.SetParent(hostTf);
            lightGo.transform.localPosition = Vector3.zero;
            var light = lightGo.AddComponent(Il2CppType.Of<Light>())?.TryCast<Light>();
            if (light != null)
            {
                light.type = LightType.Point;
                light.shadows = LightShadows.None;
                light.color = new Color(1.0f, 0.46f, 0.10f, 1.0f);
                light.range = 3.8f;
                light.intensity = 2.45f;
                state.FireLight = light;
            }

            // Attach twin procedural fire-ribbon trail meshes (one per spinning baton tip!):
            Material ribbonMat = ResolveOrCreateFireRibbonMaterial(view);
            if (ribbonMat != null)
            {
                CreateFireRibbonObject(
                    hostTf, "FireRibbonTipA", ribbonMat, weaponLayer,
                    meshFilterType, meshRendererType,
                    out state.RibbonMeshA, out state.RibbonRendererA);
                CreateFireRibbonObject(
                    hostTf, "FireRibbonTipB", ribbonMat, weaponLayer,
                    meshFilterType, meshRendererType,
                    out state.RibbonMeshB, out state.RibbonRendererB);
            }

            // Mark the corresponding hand's nunchuck airborne & immediately hide it in that palm!
            float deadline = Time.unscaledTime + (float)NunchakuDualThrowPolicy.ProjectileLifetimeSeconds + 0.35f;
            if (state.SideSign < 0)
            {
                ActiveLeftFlyingByOwner.TryGetValue(state.OwnerRaw, out int lc);
                ActiveLeftFlyingByOwner[state.OwnerRaw] = lc + 1;
                LeftHiddenDeadlineByOwner[state.OwnerRaw] = deadline;
            }
            else
            {
                ActiveRightFlyingByOwner.TryGetValue(state.OwnerRaw, out int rc);
                ActiveRightFlyingByOwner[state.OwnerRaw] = rc + 1;
                RightHiddenDeadlineByOwner[state.OwnerRaw] = deadline;
            }
            state.CountedHandStick = true;

            if (NunchakuWhipStates.TryGetValue(weaponView.Pointer, out var whipState) && whipState != null)
                SyncDualThrowHandVisibility(weaponView, whipState);
        }

        private static MaterialPropertyBlock BuildFlyingBlazingPropertyBlock()
        {
            var mpb = new MaterialPropertyBlock();
            var glow = new Color(3.2f, 1.05f, 0.18f, 1.0f);
            var warmTint = new Color(1.38f, 0.88f, 0.68f, 1.0f);
            mpb.SetColor(_propGlowColorId, glow);
            mpb.SetColor(_propEmissionColorId, glow);
            mpb.SetColor(_propBaseColorId, warmTint);
            mpb.SetColor(_propColorId, warmTint);
            return mpb;
        }

        private static Material ResolveOrCreateFireRibbonMaterial(ProjectileView view)
        {
            if (_cachedFireRibbonMaterial != null)
                return _cachedFireRibbonMaterial;

            Material donorMat = null;
            var psrType = Il2CppType.Of<ParticleSystemRenderer>();
            var rps = view.ReleasedParticleSystem;
            if (rps != null && rps.gameObject != null)
            {
                var psr = rps.gameObject.GetComponentInChildren(psrType, true)?.TryCast<ParticleSystemRenderer>();
                if (psr != null && psr.sharedMaterial != null)
                    donorMat = psr.sharedMaterial;
            }
            if (donorMat == null && view.gameObject != null)
            {
                var psr = view.gameObject.GetComponentInChildren(psrType, true)?.TryCast<ParticleSystemRenderer>();
                if (psr != null && psr.sharedMaterial != null)
                    donorMat = psr.sharedMaterial;
            }

            if (donorMat != null)
            {
                var cloned = UnityObject.Instantiate(donorMat);
                if (cloned != null)
                {
                    cloned.hideFlags = HideFlags.DontSave;
                    cloned.name = "NRFW_BlazingRibbonMat";
                    _cachedFireRibbonMaterial = cloned;
                    return _cachedFireRibbonMaterial;
                }
            }

            var fallbackShader = Shader.Find("Sprites/Default");
            if (fallbackShader != null)
            {
                var mat = new Material(fallbackShader)
                {
                    hideFlags = HideFlags.DontSave,
                    name = "NRFW_BlazingRibbonFallbackMat",
                };
                _cachedFireRibbonMaterial = mat;
            }
            return _cachedFireRibbonMaterial;
        }

        private static void CreateFireRibbonObject(
            Transform parent,
            string name,
            Material mat,
            int layer,
            Il2CppSystem.Type meshFilterType,
            Il2CppSystem.Type meshRendererType,
            out UnityMesh outMesh,
            out MeshRenderer outRenderer)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.DontSave, layer = layer };
            Transform tf = go.transform;
            tf.SetParent(parent);
            tf.localPosition = Vector3.zero;
            tf.localRotation = Quaternion.identity;
            tf.localScale = Vector3.one;

            outMesh = new UnityMesh
            {
                hideFlags = HideFlags.DontSave,
                name = name + "_Mesh",
            };
            outMesh.MarkDynamic();

            var mf = go.AddComponent(meshFilterType)?.TryCast<MeshFilter>();
            var mr = go.AddComponent(meshRendererType)?.TryCast<MeshRenderer>();
            if (mf != null) mf.sharedMesh = outMesh;
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.enabled = false;
            }
            outRenderer = mr;
        }

        private static void UpdateFireRibbonMesh(
            FireRibbonTrailRing ring,
            FireRibbonGeometryData geo,
            UnityMesh mesh,
            MeshRenderer renderer,
            ChainVec3 originWorld,
            float nowSec)
        {
            if (mesh == null || renderer == null) return;

            Span<RibbonSamplePoint> samples = stackalloc RibbonSamplePoint[NunchakuDualThrowPolicy.DefaultRibbonMaxSamples];
            int count = ring.CopyActiveNewestFirst(samples, nowSec, NunchakuDualThrowPolicy.DefaultRibbonLifetimeSec);
            if (count < 2)
            {
                if (renderer.enabled) renderer.enabled = false;
                return;
            }

            NunchakuDualThrowPolicy.BuildFireRibbonGeometry(
                samples.Slice(0, count),
                originWorld,
                nowSec,
                NunchakuDualThrowPolicy.DefaultRibbonLifetimeSec,
                NunchakuDualThrowPolicy.DefaultRibbonHeadHalfWidth,
                NunchakuDualThrowPolicy.DefaultRibbonTailHalfWidth,
                geo);

            int vCount = geo.ActiveVertexCount;
            int iCount = geo.ActiveIndexCount;
            if (vCount < 4 || iCount < 6)
            {
                if (renderer.enabled) renderer.enabled = false;
                return;
            }

            // Counter-rotate local space so origin-relative world offsets render directly in world orientation!
            Transform rTf = renderer.transform;
            rTf.rotation = Quaternion.identity;

            var verts = new Il2CppStructArray<Vector3>(vCount);
            var uvs = new Il2CppStructArray<Vector2>(vCount);
            var cols = new Il2CppStructArray<Color32>(vCount);
            for (int i = 0; i < vCount; ++i)
            {
                var v = geo.Vertices[i];
                var uv = geo.UVs[i];
                var c = geo.Colors[i];
                verts[i] = new Vector3(v.X, v.Y, v.Z);
                uvs[i] = new Vector2(uv.X, uv.Y);
                cols[i] = new Color32(c.R, c.G, c.B, c.A);
            }

            var tris = new Il2CppStructArray<int>(iCount);
            for (int i = 0; i < iCount; ++i)
                tris[i] = geo.Triangles[i];

            mesh.Clear();
            mesh.vertices = verts;
            mesh.SetUVs(0, uvs);
            mesh.colors32 = cols;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            if (!renderer.enabled) renderer.enabled = true;
        }

        private static void CleanupDualThrowProjectileVisual(IntPtr viewPtr, bool recordCatch)
        {
            if (!ActiveFlyingNunchuckViews.Remove(viewPtr, out var state))
                return;

            if (state.RibbonMeshA != null)
            {
                try { UnityObject.Destroy(state.RibbonMeshA); } catch { }
                state.RibbonMeshA = null;
            }
            if (state.RibbonMeshB != null)
            {
                try { UnityObject.Destroy(state.RibbonMeshB); } catch { }
                state.RibbonMeshB = null;
            }
            if (state.VisualHost != null)
            {
                try
                {
                    state.VisualHost.SetActive(false);
                    state.VisualHost.transform.SetParent(null);
                    UnityObject.Destroy(state.VisualHost);
                }
                catch (Exception e) { ReportError("dual-proj-cleanup-host", e); }
                state.VisualHost = null;
            }

            for (int i = 0; i < state.HiddenPhysicalRenderers.Count; ++i)
            {
                try
                {
                    var mr = state.HiddenPhysicalRenderers[i];
                    if (mr != null) mr.enabled = true;
                }
                catch (Exception e) { ReportError("dual-proj-cleanup-mr", e); }
            }
            state.HiddenPhysicalRenderers.Clear();

            if (state.OwnerRaw != 0 && state.CountedHandStick)
            {
                state.CountedHandStick = false;
                float now = Time.unscaledTime;
                if (state.SideSign < 0)
                {
                    if (recordCatch) LeftLastCatchTimeByOwner[state.OwnerRaw] = now;
                    if (ActiveLeftFlyingByOwner.TryGetValue(state.OwnerRaw, out int lc) && lc > 1)
                    {
                        ActiveLeftFlyingByOwner[state.OwnerRaw] = lc - 1;
                    }
                    else
                    {
                        ActiveLeftFlyingByOwner.Remove(state.OwnerRaw);
                        LeftHiddenDeadlineByOwner.Remove(state.OwnerRaw);
                    }
                }
                else
                {
                    if (recordCatch) RightLastCatchTimeByOwner[state.OwnerRaw] = now;
                    if (ActiveRightFlyingByOwner.TryGetValue(state.OwnerRaw, out int rc) && rc > 1)
                    {
                        ActiveRightFlyingByOwner[state.OwnerRaw] = rc - 1;
                    }
                    else
                    {
                        ActiveRightFlyingByOwner.Remove(state.OwnerRaw);
                        RightHiddenDeadlineByOwner.Remove(state.OwnerRaw);
                    }
                }

                if (EquippedNunchakuByOwner.TryGetValue(state.OwnerRaw, out var weaponView) && weaponView != null &&
                    NunchakuWhipStates.TryGetValue(weaponView.Pointer, out var whipState) && whipState != null)
                {
                    SyncDualThrowHandVisibility(weaponView, whipState);
                }
            }
        }
    }
}
