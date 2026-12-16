#nullable enable
using System;
using System.Collections.Generic;
using Il2CppMoon;
using Il2CppMoon.AnimationControl;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;

namespace NRFWJadeStaff
{
    // Native skeleton animation, 6DoF Bo Staff driver, and synchronized native Wwise audio trigger:
    // - Primary hook: MoonAnimator.OnAfterPlayableGraphEvaluated(float) Prefix
    // - Fallback hook: UpdateAnimations.Tick(ViewFrame) Postfix (guards against IL2CPP inlining)
    // Both execute after PlayableGraph evaluation and before RunPostprocessChain, MoonClothUpdate,
    // and SkinnedMeshRenderer skinning, so equipped armor and cloth follow natively.
    // Defense-in-depth: resolves HeroView directly from MoonAnimator (never solely reliant on HeroWeaponView).
    internal static unsafe class JadeStaffAnimator
    {
        private const float BlendInSeconds = 0.06f;
        private const int MaxCachedAnimators = 256;

        private static bool _hooksInstalled;
        private static int _actionCompIdx = -1;

        private static readonly Dictionary<IntPtr, HeroAnimState> StatesByHero = new();
        private static readonly Dictionary<IntPtr, HeroView?> HeroByAnimatorCache = new();
        private static readonly Dictionary<IntPtr, HeroView> KnownHeroes = new();
        private static readonly HashSet<string> LoggedClips = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<JadeStaffWeaponVisual.EquippedHeroBinding> ScratchBindings = new();

        private sealed class RigBinding
        {
            internal IntPtr AvatarPtr;
            internal string[] BoneNames = Array.Empty<string>();
            internal Transform? RootJnt;
            internal Transform? LeftGrip;
            internal Transform? RightWrist;
            internal Transform[]? Feet;
            internal Transform?[] Joints = Array.Empty<Transform?>();
            internal int MappedCount;
        }

        private sealed class HeroAnimState
        {
            internal IntPtr HeroPtr;
            internal IntPtr LastWeaponViewPtr;
            internal JadeCueCursor Cues;
            internal JadeStaffBeats Beats;
            internal bool DrivingWeapon;
            internal int LastAppliedFrame = -1;
            internal bool ActiveLastFrame;

            internal RigBinding? Rig;
            internal Quat[] SampleBuffer = Array.Empty<Quat>();

            // Cache of the actual last .jmotion pose written by us (not PlayableGraph's reset pose!)
            internal Quat[] LastAppliedRots = Array.Empty<Quat>();
            internal Vec3 LastAppliedHips;
            internal bool HasLastAppliedPose;

            // Snapshot transitions use the last displayed pose. B1 can also finish its return stroke.
            internal JadeMotionClip? LastClip;
            internal JadeActionTimingSpec? LastSpec;
            internal float LastClipTime;
            internal Quat[] PrevRotSnapshot = Array.Empty<Quat>();
            internal Vec3 PrevHipsSnapshot;
            internal WeaponPose6DoF LastAppliedWeapon = WeaponPose6DoF.Hidden;
            internal Vec3? LastChargePalm;
            internal readonly JadePoseBlend Blend = new();
            internal JadeStaffReach StaffReach;
            internal JadeChargeContact ChargeContact;
            internal bool HasCrossfadeSource;
            internal bool AlignedStart;
            internal float LastWeight;
            internal bool ReleaseAdvancesClip;
            internal bool ReleaseUsesGripReturn;
            internal bool ReleaseFromFolded;
            internal JadeGripReports RecoveryReports, GripReports, ViewReports;
            internal JadeChargeView ChargeView;
            internal float PalmScale;
            internal int PoseRestores;

            internal void Snapshot(int count, float resumeSeconds = 0)
            {
                PrevHipsSnapshot = LastAppliedHips;
                Array.Copy(LastAppliedRots, PrevRotSnapshot, count);
                ReleaseAdvancesClip = false;
                Blend.Begin(LastAppliedWeapon, resumeSeconds);
            }

            internal void EnsureBuffers(int boneCount)
            {
                if (SampleBuffer.Length < boneCount)
                    SampleBuffer = new Quat[boneCount];
                if (LastAppliedRots.Length < boneCount)
                    LastAppliedRots = new Quat[boneCount];
                if (PrevRotSnapshot.Length < boneCount)
                    PrevRotSnapshot = new Quat[boneCount];
            }
        }

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            if (_hooksInstalled || harmony == null) return;

            JadeStaffMod.PatchPrefix(
                harmony,
                typeof(MoonAnimator),
                "OnAfterPlayableGraphEvaluated",
                new[] { typeof(float) },
                typeof(void),
                typeof(JadeStaffAnimator),
                nameof(OnAfterPlayableGraphEvaluatedPrefix));

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(UpdateAnimations),
                "Tick",
                new[] { typeof(ViewFrame) },
                typeof(void),
                typeof(JadeStaffAnimator),
                nameof(OnUpdateAnimationsPostfix));

            _hooksInstalled = true;
            JadeStaffMod.Write("animator hooks installed (2/2)");
        }

        internal static void Shutdown()
        {
            ResetForWorldChange();
            _actionCompIdx = -1;
        }

        // Clears stale HeroView / MoonAnimator / RigBinding caches across scene or world reloads
        // so recycled native pointers never hit destroyed Unity objects or leak HeroAnimState.
        internal static void ResetForWorldChange()
        {
            foreach (var state in StatesByHero.Values)
            {
                FinishChargeView(state, "reset");
                if (state.LastWeaponViewPtr != IntPtr.Zero)
                    JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(state.LastWeaponViewPtr);
            }
            StatesByHero.Clear();
            HeroByAnimatorCache.Clear();
            KnownHeroes.Clear();
            LoggedClips.Clear();
            ScratchBindings.Clear();
            JadeStaffAudio.ResetForWorldChange();
        }

        private static void OnAfterPlayableGraphEvaluatedPrefix(MoonAnimator __instance, float __0)
        {
            if (!JadeStaffMod.IsEnabled || __instance == null) return;
            try
            {
                IntPtr animPtr = __instance.Pointer;
                if (animPtr == IntPtr.Zero) return;

                HeroView? hero;
                HeroWeaponView? weapon;
                if (!JadeStaffWeaponVisual.TryGetEquippedBindingForAnimator(animPtr, out hero, out weapon))
                {
                    hero = ResolveHeroForAnimator(__instance, animPtr);
                    if (hero == null) return;
                    weapon = ResolveWeaponViewForHero(hero);
                }

                if (hero != null && hero.Pointer != IntPtr.Zero)
                    KnownHeroes[hero.Pointer] = hero;

                EvaluateHero(hero!, weapon, __0, viaPrimary: true);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("animator-primary", e);
            }
        }

        private static void OnUpdateAnimationsPostfix(ViewFrame __0)
        {
            if (!JadeStaffMod.IsEnabled) return;
            try
            {
                float dt = Time.deltaTime;
                JadeStaffWeaponVisual.CopyActiveBindings(ScratchBindings);
                for (int i = 0; i < ScratchBindings.Count; ++i)
                {
                    var binding = ScratchBindings[i];
                    if (binding.Hero == null) continue;
                    KnownHeroes[binding.Hero.Pointer] = binding.Hero;
                    EvaluateHero(binding.Hero, binding.Weapon, dt, viaPrimary: false);
                }

                if (KnownHeroes.Count > 0)
                {
                    List<IntPtr>? deadKeys = null;
                    foreach (var kv in KnownHeroes)
                    {
                        var hero = kv.Value;
                        if (hero == null || hero.Pointer == IntPtr.Zero)
                        {
                            deadKeys ??= new List<IntPtr>(2);
                            deadKeys.Add(kv.Key);
                            continue;
                        }
                        EvaluateHero(hero, ResolveWeaponViewForHero(hero), dt, viaPrimary: false);
                    }
                    if (deadKeys != null)
                    {
                        for (int i = 0; i < deadKeys.Count; ++i)
                        {
                            IntPtr deadPtr = deadKeys[i];
                            JadeStaffAudio.ForgetHero(deadPtr);
                        KnownHeroes.Remove(deadPtr);
                            if (StatesByHero.Remove(deadPtr, out var removed))
                            FinishChargeView(removed, "removed");
                        }
                    }
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("animator-fallback", e);
            }
        }

        private static HeroView? ResolveHeroForAnimator(MoonAnimator animator, IntPtr animPtr)
        {
            if (HeroByAnimatorCache.TryGetValue(animPtr, out var cached))
            {
                // Keep genuine null entries (non-hero animators) and live HeroViews;
                // invalidate entries whose native Unity HeroView was destroyed on scene reload.
                if (ReferenceEquals(cached, null) || cached != null)
                    return cached;
                HeroByAnimatorCache.Remove(animPtr);
            }

            if (HeroByAnimatorCache.Count >= MaxCachedAnimators)
                HeroByAnimatorCache.Clear();

            HeroView? found = null;
            try
            {
                found = animator.GetComponentInParent<HeroView>();
            }
            catch
            {
                found = null;
            }

            HeroByAnimatorCache[animPtr] = found;
            return found;
        }

        private static HeroWeaponView? ResolveWeaponViewForHero(HeroView hero)
        {
            if (hero == null || hero.Pointer == IntPtr.Zero) return null;
            if (JadeStaffWeaponVisual.TryGetWeaponViewForHero(hero.Pointer, out var tracked))
                return tracked;
            try
            {
                return hero.RightHandItemView?.TryCast<HeroWeaponView>();
            }
            catch
            {
                return null;
            }
        }

        private static void EvaluateHero(HeroView hero, HeroWeaponView? weaponView, float deltaTime, bool viaPrimary)
        {
            if (hero == null) return;
            IntPtr heroPtr = hero.Pointer;
            if (heroPtr == IntPtr.Zero) return;
            if (!hero.gameObject.activeInHierarchy || !hero.IsBoundToEntity)
            {
                JadeStaffAudio.StopCharge(heroPtr);
                if (StatesByHero.TryGetValue(heroPtr, out var inactive))
                    FinishChargeView(inactive, "unbound");
                return;
            }

            int frameCount = Time.frameCount;
            if (!StatesByHero.TryGetValue(heroPtr, out var state))
            {
                state = new HeroAnimState { HeroPtr = heroPtr };
                StatesByHero[heroPtr] = state;
            }

            IntPtr weaponPtr = weaponView != null ? weaponView.Pointer : IntPtr.Zero;
            if (state.LastWeaponViewPtr != weaponPtr)
            {
                if (state.Cues.Action == JadeStaffPolicy.ActionChargeHoldGuid)
                    JadeStaffAudio.StopCharge(heroPtr);
                FinishChargeView(state, "weapon-view");
            }
            if (state.LastAppliedFrame == frameCount)
            {
                // A second graph evaluation can write the native pose over this
                // frame's recovery. Restore the cached body without spending
                // another tick, advancing cues or applying the prop twice.
                if (state.ActiveLastFrame && state.HasLastAppliedPose &&
                    JadePoseBlend.FollowWrist(state.LastClip, state.Cues.Action,
                        weaponPtr == state.LastWeaponViewPtr ? state.LastChargePalm : null) &&
                    JadePoseBlend.InGripRecovery(state.LastClip, state.LastSpec, state.LastClipTime) &&
                    (!state.Blend.Releasing || state.ReleaseUsesGripReturn) &&
                    state.Rig is { } priorRig && priorRig.RootJnt != null &&
                    hero.AvatarView != null && hero.AvatarView.Pointer == priorRig.AvatarPtr &&
                    !hero.IsDead && !hero.IsUsedOnCinematic && BodyWasReset(state, priorRig))
                {
                    float priorWeight = state.LastWeight;
                    WriteBody(state, priorRig, state.LastAppliedHips, state.LastAppliedRots, 1);
                    state.LastWeight = priorWeight;
                    ++state.PoseRestores;
                }
                return;
            }
            if (state.ActiveLastFrame)
            {
                int frameGap = frameCount - state.LastAppliedFrame;
                if (frameGap < 0 || frameGap > 4)
                {
                    InvalidatePose(state);
                }
                else if (state.LastWeaponViewPtr != weaponPtr)
                {
                    if (state.LastWeaponViewPtr != IntPtr.Zero)
                        JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(state.LastWeaponViewPtr);
                    state.DrivingWeapon = false;
                    state.LastAppliedWeapon = WeaponPose6DoF.Hidden;
                    state.LastChargePalm = null;
                    if (state.Blend.Charge.Active)
                    {
                        // The old snapshot contains the previous prop and
                        // grip. Do not blend either into a replacement view.
                        state.HasCrossfadeSource = false;
                        state.Blend.Begin(WeaponPose6DoF.Hidden);
                    }
                }
            }
            state.LastAppliedFrame = frameCount;
            state.LastWeaponViewPtr = weaponPtr;

            if (hero.IsDead || hero.IsUsedOnCinematic)
            {
                if (state.Cues.Action != 0) ReleaseActiveState(state, hero.IsDead ? "dead" : "cinematic");
                return;
            }

            // The native two-handed Polearm moveset owns locomotion and the hand socket.
            // Only a mapped action or its short release blend may write the pose.
            if (!TryReadActiveCustomAction(hero, out long actionGuid, out int reqId, out float actionTimeSec,
                    out bool holdingInput, out string clipId, out int tick, out float alpha, out long nativeLayerActionGuid))
            {
                // Let the pose fade independently. Audio ends as soon as the hold leaves the layer.
                if (state.Cues.Action == JadeStaffPolicy.ActionChargeHoldGuid)
                    JadeStaffAudio.StopCharge(heroPtr);
                if (state.Cues.Action != 0 && (!state.ActiveLastFrame || !FadeToNative(hero, state, deltaTime, nativeLayerActionGuid)))
                    ReleaseActiveState(state, nativeLayerActionGuid == 0 ? "idle" : "native");
                return;
            }

            if (state.Cues.Action == JadeStaffPolicy.ActionChargeHoldGuid &&
                (actionGuid != state.Cues.Action || reqId != state.Cues.RequestId))
                JadeStaffAudio.StopCharge(heroPtr);

            if (!JadeStaffAssets.TryGetMotionClip(clipId, out var clip) || clip == null || clip.BoneNames.Length == 0)
            {
                if (state.Cues.Action != 0)
                    ReleaseActiveState(state, "no-clip");
                return;
            }

            var avatar = hero.AvatarView;
            if (avatar == null || !avatar.gameObject.activeInHierarchy)
            {
                // The execution is still live during a transient avatar rebuild.
                if (state.ActiveLastFrame) InvalidatePose(state);
                return;
            }

            var previousRig = state.Rig;
            var rig = ResolveRigBinding(avatar, clip.BoneNames, state);
            if (rig == null || rig.MappedCount == 0 || rig.RootJnt == null)
            {
                if (state.ActiveLastFrame) InvalidatePose(state);
                return;
            }

            if (LoggedClips.Add(clip.ClipId))
            {
                JadeStaffMod.Write("native animator active: clip=" + clip.ClipId +
                    " source=" + (viaPrimary ? "OnAfterPlayableGraphEvaluated" : "UpdateAnimations.Tick-fallback") +
                    " joints=" + rig.MappedCount + "/" + clip.BoneNames.Length +
                    " root=" + rig.RootJnt.name +
                    " weaponTrack=" + clip.HasWeaponTrack +
                    " weaponBound=" + (weaponPtr != IntPtr.Zero));
            }

            int boneCount = clip.BoneNames.Length;
            state.EnsureBuffers(boneCount);

            // Never blend array indices across a replacement avatar or a reordered skeleton.
            if (state.ActiveLastFrame && !ReferenceEquals(previousRig, rig))
                InvalidatePose(state);

            // The cue cursor belongs to the execution. Keep it through render gaps,
            // rig changes and prediction corrections, independently of the pose cache.
            int clipFrame = (int)MathF.Floor(MathF.Max(0f, actionTimeSec * clip.FrameRate));
            var studio = clip.StudioTiming?.Studio;
            JadeActionTimingSpec? activeSpec = clip.StudioTiming ??
                (JadeStaffRegistry.TryGetRegisteredSpec(actionGuid, out var registeredSpec) ? registeredSpec : null);
            long prevActionGuid = state.Cues.Action;
            int prevRequest = state.Cues.RequestId;
            bool actionChanged = state.Cues.Advance(actionGuid, reqId, clipFrame, out int previousFrame);
            bool resume = state.ActiveLastFrame && state.ReleaseAdvancesClip && state.ReleaseUsesGripReturn &&
                ReferenceEquals(clip, state.LastClip) &&
                state.Blend.CanResumeGrip(clip, actionChanged, state.LastClipTime, actionTimeSec,
                    activeSpec, state.LastChargePalm);
            if (resume && state.LastClipTime >= clip.DurationSeconds)
            {
                // A repeated prediction of the same finished action must not
                // restart the wrist return or rewind a displayed final sample.
                if (!FadeToNative(hero, state, deltaTime, 0)) ReleaseActiveState(state);
                return;
            }
            if (actionChanged || state.Blend.Releasing || !state.ActiveLastFrame)
            {
                state.ChargeContact = default;
                state.Beats = JadeStaffBeats.From(activeSpec);
                state.StaffReach = JadeRun187.IsRun(actionGuid) ? default : ReadStaffReach(activeSpec, ref state.Beats, out state.ChargeContact);
                state.HasCrossfadeSource = !resume && state.ActiveLastFrame && state.HasLastAppliedPose;
                bool joined = studio != null && !state.Blend.Releasing && state.LastClip?.StudioTiming is { Studio: { } prior } previous &&
                    prior.Start + previous.NextAttackStartFrame == studio.Start &&
                    System.Math.Abs(state.LastClipTime * 60 - previous.NextAttackStartFrame) <= 3;
                state.AlignedStart = state.HasCrossfadeSource && actionChanged &&
                    (joined || JadePoseBlend.MatchesStart(clip, state.LastAppliedHips, state.LastAppliedRots,
                        state.LastAppliedWeapon, state.LastChargePalm));
                if (state.HasCrossfadeSource)
                {
                    bool handoff = actionChanged && !state.Blend.Releasing && state.LastWeight >= 0.999f && !state.AlignedStart;
                    state.Snapshot(boneCount, actionChanged ? 0 : actionTimeSec);
                    if (handoff && studio == null)
                    {
                        if (prevActionGuid == JadeStaffPolicy.ActionJadeB1Guid &&
                            actionGuid == JadeStaffPolicy.ActionJadeB2Guid && state.LastClip != null)
                            state.Blend.ContinueB1(state.LastClip, state.LastClipTime);
                        else
                            state.Blend.Charge = JadeChargeGrip.Begin(prevActionGuid, actionGuid, state.LastClipTime,
                                state.LastAppliedWeapon, state.LastChargePalm, state.StaffReach, clip,
                                state.LastClip?.StudioTiming?.Studio?.UseComboCadence == true);
                    }
                }
                else
                {
                    state.ReleaseAdvancesClip = false;
                    state.Blend.Begin(WeaponPose6DoF.Hidden);
                    if (resume)
                    {
                        state.Blend.SampleTime(tick - 1, state.LastClipTime, 1, clip);
                        actionTimeSec = MathF.Max(state.LastClipTime, actionTimeSec);
                    }
                }
            }
            if (actionChanged)
            {
                FinishChargeView(state, JadeChargeView.Label(actionGuid));
                if ((actionGuid == JadeStaffPolicy.ActionChargeHoldGuid || JadeChargeGrip.IsRelease(actionGuid)) &&
                    state.ViewReports.TryTake(actionGuid))
                {
                    state.ChargeView = new JadeChargeView(actionGuid, reqId, prevActionGuid, prevRequest,
                        state.ActiveLastFrame ? state.LastClipTime * 60 : -1, state.Blend.Charge.Active, state.AlignedStart);
                }
                state.PoseRestores = 0;
                JadeStaffAudio.OnActionChanged(hero, weaponView, prevActionGuid, actionGuid, reqId);
            }
            if (clipFrame > previousFrame)
                JadeStaffAudio.TriggerActionFrameEvents(hero, weaponView, actionGuid, reqId, previousFrame, clipFrame,
                    holdingInput, clip.StudioTiming, state.ChargeContact, state.Beats);

            float renderTime = state.Blend.SampleTime(tick, actionTimeSec, alpha, clip);
            float poseTime = state.Blend.TargetPoseTime(renderTime);
            clip.Sample(
                poseTime,
                state.SampleBuffer,
                out Vec3 hipsPos,
                out _,
                out _,
                out WeaponPose6DoF weaponPose);
            // The two run takes already include Studio's authored telescoping track.
            if (studio != null && !JadeRun187.IsRun(actionGuid))
                weaponPose = state.StaffReach.Apply(weaponPose, poseTime * clip.FrameRate,
                    state.Blend.Source.Visible && state.Blend.Source.LocalScale.Z <= 0.48f);
            if (studio == null && clip.HasWeaponTrack && weaponPose.Visible)
                weaponPose = weaponPose with
                {
                    LocalRotation = JadePoseBlend.StaffRotation(clip.WeaponTrack, poseTime * clip.FrameRate)
                };

            float duration = clip.DurationSeconds;
            float clampedTime = System.Math.Clamp(renderTime, 0f, duration);
            float inWeight = state.HasCrossfadeSource
                ? 1.0f
                : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(clampedTime / BlendInSeconds));
            float remaining = MathF.Max(0f, duration - clampedTime);
            float blendOutSeconds = JadePoseBlend.ComputeBlendOutSeconds(activeSpec, duration, clip.FrameRate);
            float outWeight = blendOutSeconds > 1e-4f
                ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(remaining / blendOutSeconds))
                : 1.0f;
            float weight = MathF.Min(inWeight, outWeight);

            if (state.HasCrossfadeSource && !state.AlignedStart)
            {
                float xfT = state.Blend.Weight(clampedTime, actionGuid);
                if (xfT < 0.999f)
                {
                    state.Blend.SampleFollowThrough(clampedTime, state.PrevRotSnapshot, ref state.PrevHipsSnapshot);
                    float bodyWeight = state.Blend.Charge.BodyWeight(xfT);
                    hipsPos = Vec3.Lerp(state.PrevHipsSnapshot, hipsPos, bodyWeight);
                    for (int i = 0; i < boneCount; ++i)
                        state.SampleBuffer[i] = JadePoseBlend.BlendRotation(state.PrevRotSnapshot[i],
                            state.SampleBuffer[i], state.LastAppliedRots[i], bodyWeight);
                    state.Blend.Charge.ApplyStance(state.PrevRotSnapshot, state.SampleBuffer, xfT);
                    weaponPose = state.Blend.BlendStaff(weaponPose, xfT, state.LastAppliedWeapon.LocalRotation);
                }
                // Even a shortened charge cut must not re-enter the native
                // blend-in on the next render if a contact moved earlier.
                else if (!state.Blend.Charge.Active || clampedTime >= BlendInSeconds)
                {
                    state.HasCrossfadeSource = false;
                    state.Blend.Charge = default;
                }
            }

            WriteBody(state, rig, hipsPos, state.SampleBuffer, weight);

            // Keep the animated staff in skeleton root space.
            state.LastChargePalm = null;
            if (weaponPtr != IntPtr.Zero)
            {
                state.DrivingWeapon = clip.HasWeaponTrack || actionGuid == JadeStaffPolicy.ActionRunShadowKickGuid ||
                    JadeStaffPolicy.IsJadeRazorRangActionGuid(actionGuid);
                if (state.DrivingWeapon)
                {
                    weaponPose = FitChargeGrip(state, rig, clip, clampedTime, weaponPose);
                    state.LastAppliedWeapon = JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                        weaponPtr, rig.RootJnt, weaponPose, weight, actionGuid,
                        trail: new JadeTrailPose(state.Beats, reqId, poseTime * clip.FrameRate));
                    if (state.ChargeView.Action != 0)
                        state.ChargeView.Observe(clampedTime * clip.FrameRate, state.LastAppliedWeapon,
                            state.LastChargePalm, state.PalmScale);
                }
                else
                {
                    JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(weaponPtr);
                    state.LastAppliedWeapon = WeaponPose6DoF.Hidden;
                }
            }

            state.LastClip = clip;
            state.LastSpec = activeSpec;
            state.LastClipTime = clampedTime;
            state.ActiveLastFrame = true;
        }

        private static WeaponPose6DoF FitChargeGrip(HeroAnimState state, RigBinding rig,
            JadeMotionClip clip, float seconds, WeaponPose6DoF pose)
        {
            var grip = state.Blend.Charge;
            if (!pose.Visible || !grip.NeedsPalm(state.Cues.Action, seconds, state.StaffReach) ||
                rig.RootJnt == null) return pose;
            if (state.LastWeight >= .999f && rig.Feet != null && rig.Joints[0] is { } hips &&
                JadeChargeGrip.Standing(seconds, state.StaffReach))
            {
                float lowest = float.PositiveInfinity;
                foreach (var foot in rig.Feet)
                {
                    if (foot == null) { lowest = float.NaN; break; }
                    lowest = System.Math.Min(lowest, rig.RootJnt.InverseTransformPoint(foot.position).y);
                }
                float rise = JadeChargeGrip.StandLift(seconds, state.StaffReach, lowest);
                if (rise > 0)
                {
                    var p = state.LastAppliedHips;
                    hips.localPosition = new Vector3(p.X, p.Y + rise, p.Z);
                    state.LastAppliedHips = p with { Y = p.Y + rise };
                    pose = pose with { LocalPosition = pose.LocalPosition with { Y = pose.LocalPosition.Y + rise } };
                }
            }

            // Measure the actual displayed joints, not the graph pose before
            // WriteBody or the unblended clip sampled for this render.
            var palm = JadeStaffWeaponVisual.ChargePalm(state.LastWeaponViewPtr, rig.RootJnt,
                rig.RightWrist, rig.LeftGrip, out float scale);
            // Keep one coordinate basis throughout ReturnToGrip.
            if (!state.Blend.Releasing)
            {
                state.LastChargePalm = palm;
                state.PalmScale = scale;
            }
            return grip.Fit(pose, palm, scale, seconds, clip, state.StaffReach);
        }

        // Snapshot contact bounds once per execution. Live edits are published between actions.
        private static JadeStaffReach ReadStaffReach(JadeActionTimingSpec? spec, ref JadeStaffBeats beats, out JadeChargeContact contact)
        {
            contact = default;
            var reach = JadeStaffReach.From(spec);
            if (reach.Action == 0 || !JadeStaffRegistry.TryGetRegisteredAction(reach.Action, out var action))
                return reach;
            var colliders = action.TimelineData?.WeaponColliders;
            if (colliders == null) return reach;
            const float framesPerRaw = JadeStaffPolicy.TargetFramerate / (float)JadeStaffPolicy.RawFpOne;
            for (int i = 0; i < colliders.Count; i++)
            {
                var col = colliders[i];
                if (col == null) continue;
                int start = (int)MathF.Round(col.StartTime.RawValue * framesPerRaw);
                int end = (int)MathF.Round(col.EndTime.RawValue * framesPerRaw);
                beats.SetWindow(col.SubDamageId, start, end);
                if (JadeStaffPolicy.IsFootCollider(col.ColliderIdRef.Id.Value)) continue;
                reach = reach.Include(start, end);
                if (JadeChargeGrip.IsRelease(reach.Action)) contact.Include(start, end);
            }
            return reach;
        }

        private static bool BodyWasReset(HeroAnimState state, RigBinding rig)
        {
            var pelvis = rig.Joints[0];
            if (pelvis == null) return false;
            var p = pelvis.localPosition;
            var prior = state.LastAppliedHips;
            if (MathF.Abs(p.x - prior.X) > .01f || MathF.Abs(p.y - prior.Y) > .01f ||
                MathF.Abs(p.z - prior.Z) > .01f) return true;
            // An upper-body layer can reset just the arms while leaving
            // the legs and the pelvis at the pose we already wrote.
            for (int i = 0; i < rig.Joints.Length; i++)
            {
                var joint = rig.Joints[i];
                if (joint == null) continue;
                Quaternion q = joint.localRotation;
                if (JadePoseBlend.JointWasReset(new Quat(q.x, q.y, q.z, q.w), state.LastAppliedRots[i]))
                    return true;
            }
            return false;
        }

        private static void WriteBody(HeroAnimState state, RigBinding rig, Vec3 hips, Quat[] rotations, float weight,
            bool returningGrip = false)
        {
            // Repeated shortest-arc blends from the original pose can switch
            // sides as the live native wrist crosses 180 degrees.
            float displayWeight = weight;
            if (returningGrip && weight < 1)
            {
                weight = 1 - JadePoseBlend.ReturnFraction(state.LastWeight, weight);
                hips = state.LastAppliedHips;
                rotations = state.LastAppliedRots;
            }
            Transform? pelvis = rig.Joints[0];
            if (pelvis != null)
            {
                var target = new Vector3(hips.X, hips.Y, hips.Z);
                var written = weight >= 0.999f ? target : Vector3.Lerp(pelvis.localPosition, target, weight);
                pelvis.localPosition = written;
                state.LastAppliedHips = new Vec3(written.x, written.y, written.z);
            }

            for (int i = 0; i < rig.Joints.Length; ++i)
            {
                Transform? joint = rig.Joints[i];
                Quat q = rotations[i];
                if (joint == null)
                {
                    state.LastAppliedRots[i] = q;
                    continue;
                }
                var target = new Quaternion(q.X, q.Y, q.Z, q.W);
                var written = weight >= 0.999f ? target : Quaternion.Slerp(joint.localRotation, target, weight);
                joint.localRotation = written;
                state.LastAppliedRots[i] = new Quat(written.x, written.y, written.z, written.w).Normalized();
            }
            state.HasLastAppliedPose = true;
            state.LastWeight = displayWeight;
        }

        private static bool FadeToNative(HeroView hero, HeroAnimState state, float deltaTime, long nativeLayerActionGuid)
        {
            var rig = state.Rig;
            var avatar = hero.AvatarView;
            if (rig == null || rig.RootJnt == null || avatar == null || rig.AvatarPtr != avatar.Pointer ||
                !avatar.gameObject.activeInHierarchy || state.LastWeight <= (state.Blend.LateChange ? 0 : .001f) || !state.HasLastAppliedPose)
                return false;

            bool idleExit = nativeLayerActionGuid == 0;
            var releaseSpec = state.LastClip?.StudioTiming ?? state.LastSpec;
            if (!state.Blend.Releasing)
            {
                float startWeight = state.LastWeight;
                bool fromFolded = state.Blend.Source.Visible && state.Blend.Source.LocalScale.Z <= 0.48f;
                bool canAdvanceClip = idleExit && state.LastClip != null &&
                    rig.Joints.Length == state.LastClip.BoneNames.Length &&
                    (!state.HasCrossfadeSource || state.AlignedStart);
                bool gripRecovery = canAdvanceClip &&
                    JadePoseBlend.InGripRecovery(state.LastClip, releaseSpec, state.LastClipTime);
                state.Snapshot(rig.Joints.Length);
                state.ReleaseAdvancesClip = canAdvanceClip;
                state.ReleaseUsesGripReturn = gripRecovery;
                state.ReleaseFromFolded = fromFolded;
                if (canAdvanceClip)
                    state.Blend.BeginRelease(state.LastAppliedWeapon, startWeight,
                        gripRecovery ? JadePoseBlend.GripRelease : JadePoseBlend.IdleRelease);
                else
                    state.Blend.BeginRelease(state.LastAppliedWeapon, 1f,
                        idleExit ? JadePoseBlend.IdleRelease : JadePoseBlend.ActionCancelRelease);
            }
            else if (state.ReleaseAdvancesClip && !idleExit)
            {
                // A native action (e.g. Dodge / QuickDodge) began mid-idle-release: snapshot the
                // current displayed pose and immediately switch to snappy action-cancel fade.
                state.Snapshot(rig.Joints.Length);
                state.ReleaseUsesGripReturn = false;
                state.Blend.BeginRelease(state.LastAppliedWeapon, 1f, JadePoseBlend.ActionCancelRelease);
            }

            var advancingClip = state.ReleaseAdvancesClip ? state.LastClip : null;
            float beforeRelease = state.LastClipTime;
            bool spin = state.ReleaseUsesGripReturn && advancingClip?.TwoHandedRecovery == true;
            long lastActionGuid = state.Cues.Action;
            bool followWrist = state.ReleaseUsesGripReturn &&
                JadePoseBlend.FollowWrist(advancingClip, lastActionGuid, state.LastChargePalm);
            var nativeGrip = followWrist && state.DrivingWeapon
                ? JadeStaffWeaponVisual.NativeGripRotation(state.LastWeaponViewPtr, rig.RootJnt, state.Blend,
                    rig.RightWrist, rig.LeftGrip) : null;
            var pelvis = rig.Joints[0];
            if (followWrist && beforeRelease >= advancingClip!.DurationSeconds && pelvis != null)
            {
                var p = pelvis.localPosition;
                Quaternion q = pelvis.localRotation;
                state.Blend.ObserveNative(new Vec3(p.x, p.y, p.z), new Quat(q.x, q.y, q.z, q.w),
                    nativeGrip, state.LastWeight, deltaTime);
            }
            float weight = state.Blend.AdvanceRelease(deltaTime, advancingClip, releaseSpec, ref state.LastClipTime, followWrist);
            if (weight <= (state.Blend.LateChange ? 0 : .001f))
            {
                if (state.Blend.GripSamples > 0 && state.GripReports.TryTake(lastActionGuid, spin))
                {
                    string detail = followWrist && nativeGrip is { } target
                        ? $" peakSample={state.Blend.PeakGripSample} exitDeg={state.Blend.HandoffDegrees(target):F1}" +
                            $" restored={state.PoseRestores} staleMounts={state.Blend.StaleMounts} lateChange={state.Blend.LateChange}"
                        : "";
                    JadeStaffMod.Write($"grip return clip={state.LastClip?.ClipId} idle={idleExit} samples={state.Blend.GripSamples} peakDeg={state.Blend.PeakGripDegrees:F1}{detail}" +
                        ChargeRequest(state.Cues));
                }
                return false;
            }

            if (advancingClip is { } lastClip &&
                rig.Joints.Length == lastClip.BoneNames.Length)
            {
                state.EnsureBuffers(rig.Joints.Length);
                lastClip.Sample(
                    state.LastClipTime,
                    state.SampleBuffer,
                    out Vec3 hipsPos,
                    out _,
                    out _,
                    out WeaponPose6DoF weaponPose);
                var studio = lastClip.StudioTiming?.Studio;
                if (studio != null && !JadeRun187.IsRun(lastActionGuid))
                    weaponPose = state.StaffReach.Apply(weaponPose, state.LastClipTime * lastClip.FrameRate, state.ReleaseFromFolded);
                if (studio == null && lastClip.HasWeaponTrack && weaponPose.Visible)
                    weaponPose = weaponPose with
                    {
                        LocalRotation = JadePoseBlend.StaffRotation(lastClip.WeaponTrack, state.LastClipTime * lastClip.FrameRate)
                    };

                bool returning = state.ReleaseUsesGripReturn && state.LastClipTime >= lastClip.DurationSeconds;
                WriteBody(state, rig, hipsPos, state.SampleBuffer, weight, returning && followWrist);
                // A hidden throw track still owns the renderer until this fade ends.
                if (state.LastWeaponViewPtr != IntPtr.Zero && state.DrivingWeapon)
                {
                    // ReturnToGrip captures its relative offset on the first
                    // sample. Seed it with the corrected end, not the raw stand.
                    if (JadeChargeGrip.IsRelease(lastActionGuid) && (!returning || state.Blend.GripSamples == 0))
                        weaponPose = FitChargeGrip(state, rig, lastClip, state.LastClipTime, weaponPose);
                    state.LastAppliedWeapon = JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                        state.LastWeaponViewPtr, rig.RootJnt, weaponPose, weight, lastActionGuid,
                        returning ? state.Blend : null, nativeGrip, rig.LeftGrip, rig.RightWrist);
                }
                if (beforeRelease < lastClip.DurationSeconds && state.LastClipTime >= lastClip.DurationSeconds &&
                    state.ReleaseUsesGripReturn && state.RecoveryReports.TryTake(lastActionGuid))
                {
                    JadeStaffMod.Write($"recovery pose clip={lastClip.ClipId} frame={lastClip.FrameCount - 1} weight={weight:F3}" +
                        ChargeRequest(state.Cues));
                }
                return true;
            }

            WriteBody(state, rig, state.PrevHipsSnapshot, state.PrevRotSnapshot, weight);
            // A hidden throw track still owns the renderer until this fade ends.
            if (state.LastWeaponViewPtr != IntPtr.Zero && state.DrivingWeapon)
                state.LastAppliedWeapon = JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                    state.LastWeaponViewPtr, rig.RootJnt, state.Blend.Source, weight, lastActionGuid,
                    state.Blend);
            return true;
        }

        private static string ChargeRequest(JadeCueCursor cues) =>
            JadeChargeGrip.IsRelease(cues.Action)
                ? $" branch={JadeChargeView.Label(cues.Action)} request={cues.RequestId}" : "";

        private static void FinishChargeView(HeroAnimState state, string exit)
        {
            var trace = state.ChargeView;
            if (trace.Action == 0) return;
            state.ChargeView = default;
            string gap = trace.Samples > 0 ? $"peakGapCm={trace.PeakCm:F2} peakFrame={trace.PeakFrame:F1}" : "peakGapCm=na";
            JadeStaffMod.Write($"charge view branch={JadeChargeView.Label(trace.Action)} request={trace.Request}" +
                $" from={JadeChargeView.Label(trace.Source)} fromReq={trace.SourceRequest} fromFrame={trace.SourceFrame:F1}" +
                $" blend={trace.Blended} aligned={trace.Aligned} palmSamples={trace.Samples} {gap} exit={exit}");
        }

        private static void ReleaseActiveState(HeroAnimState state, string reason = "idle")
        {
            FinishChargeView(state, reason);
            InvalidatePose(state);
            state.Cues = default;
            JadeStaffAudio.OnActionReleased(state.HeroPtr);
        }

        private static void InvalidatePose(HeroAnimState state)
        {
            state.DrivingWeapon = false;
            state.ActiveLastFrame = false;
            state.HasCrossfadeSource = false;
            state.ReleaseAdvancesClip = false;
            state.ReleaseUsesGripReturn = false;
            state.ReleaseFromFolded = false;
            state.LastClip = null;
            state.LastSpec = null;
            state.HasLastAppliedPose = false;
            state.LastChargePalm = null;
            state.Blend.Charge = default;
            state.LastAppliedWeapon = WeaponPose6DoF.Hidden;
            if (state.LastWeaponViewPtr != IntPtr.Zero)
                JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(state.LastWeaponViewPtr);
        }

        private static bool TryReadActiveCustomAction(
            HeroView hero,
            out long actionGuid,
            out int reqId,
            out float actionTimeSec,
            out bool holdingInput,
            out string clipId,
            out int tick,
            out float alpha,
            out long nativeLayerActionGuid)
        {
            tick = 0;
            alpha = 1;
            actionGuid = 0;
            nativeLayerActionGuid = 0;
            reqId = 0;
            actionTimeSec = 0f;
            holdingInput = false;
            clipId = "";

            Frame? frame = hero.PredictedFrame ?? hero.VerifiedFrame ?? ViewFrame.Active?.GetQtn() ?? ViewFrame.Active?.GetQtnVerified();
            if (frame == null) return false;

            EntityRef entity = hero.EntityRef;
            if (!entity.IsValid) return false;

            if (_actionCompIdx <= 0)
                _actionCompIdx = ComponentTypeId.GetComponentIndex("ActionComponent");
            if (_actionCompIdx <= 0 || !frame.Has(entity, _actionCompIdx))
                return false;

            var ac = (ActionComponent*)frame.GetPointer(entity, _actionCompIdx);
            if (ac == null) return false;

            actionGuid = ac->ActionLayerData.Id.Value;
            nativeLayerActionGuid = actionGuid;
            if (!JadeStaffPolicy.TryGetClipIdForActionGuid(actionGuid, out clipId))
                return false;

            reqId = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
            actionTimeSec = (float)(ac->ActionCtx.Time.RawValue / (double)JadeStaffPolicy.RawFpOne);
            holdingInput = ac->ActionCtx.HoldingInput;
            tick = frame.GameFrameNumber;
            alpha = frame.Game?.InterpolationFactor ?? 1f;
            return true;
        }

        // Strict TieShanKao-style rig binding: locate the primary root_JNT under SkeletonGroup
        // (verified as direct parent of spineC1_mainJoint1_JNT) and bind joints strictly within its subtree
        // so attached armor/costume rigs with duplicate bone names can never hijack transforms.
        private static RigBinding? ResolveRigBinding(CharacterViewAvatar avatar, string[] names, HeroAnimState state)
        {
            IntPtr avatarPtr = avatar.Pointer;
            if (state.Rig != null &&
                state.Rig.AvatarPtr == avatarPtr &&
                state.Rig.RootJnt != null && state.Rig.Joints[0] != null &&
                (ReferenceEquals(state.Rig.BoneNames, names) ||
                 state.Rig.BoneNames.AsSpan().SequenceEqual(names)))
            {
                return state.Rig;
            }

            var tree = avatar.SkeletonGroup != null ? avatar.SkeletonGroup.transform : avatar.transform;
            if (tree == null) return null;

            string hipsName = names[0];
            Transform? primaryRootJnt = FindPrimaryRootJnt(tree, hipsName);
            if (primaryRootJnt == null && avatar.transform != null && avatar.transform.Pointer != tree.Pointer)
                primaryRootJnt = FindPrimaryRootJnt(avatar.transform, hipsName);
            if (primaryRootJnt == null)
                primaryRootJnt = tree;

            var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var subtreeTransforms = primaryRootJnt.GetComponentsInChildren<Transform>(true);
            if (subtreeTransforms != null)
            {
                for (int i = 0; i < subtreeTransforms.Length; ++i)
                {
                    var t = subtreeTransforms[i];
                    if (t != null && !string.IsNullOrEmpty(t.name))
                        byName.TryAdd(t.name, t);
                }
            }

            int n = names.Length;
            var joints = new Transform?[n];
            int mapped = 0;
            for (int i = 0; i < n; ++i)
            {
                string key = names[i];
                if (byName.TryGetValue(key, out var joint) && joint != null &&
                    (joint.Pointer == primaryRootJnt.Pointer || joint.IsChildOf(primaryRootJnt)))
                {
                    joints[i] = joint;
                    ++mapped;
                }
            }

            byName.TryGetValue("armL1_hand_weapon_socket", out var leftGrip);
            byName.TryGetValue("armR1_mainJoint3_JNT", out var rightWrist);
            // The pelvis offset above is in skeleton root coordinates.
            // On another hierarchy or an incomplete rig, keep the raw pose.
            Transform[]? feet = null;
            if (joints[0]?.parent?.Pointer == primaryRootJnt.Pointer &&
                byName.TryGetValue("footL1_heelJoint_JNT", out var heelL) &&
                byName.TryGetValue("footL1_tipJoint_JNT", out var toeL) &&
                byName.TryGetValue("footR1_heelJoint_JNT", out var heelR) &&
                byName.TryGetValue("footR1_tipJoint_JNT", out var toeR))
                feet = new[] { heelL, toeL, heelR, toeR };

            var rig = new RigBinding
            {
                Feet = feet,
                AvatarPtr = avatarPtr,
                LeftGrip = leftGrip,
                RightWrist = rightWrist,
                BoneNames = names,
                RootJnt = primaryRootJnt,
                Joints = joints,
                MappedCount = mapped,
            };
            state.Rig = rig;
            return rig;
        }

        private static Transform? FindPrimaryRootJnt(Transform searchRoot, string hipsBoneName)
        {
            var all = searchRoot.GetComponentsInChildren<Transform>(true);
            if (all == null) return null;

            Transform? fallbackRootJnt = null;
            for (int i = 0; i < all.Length; ++i)
            {
                var t = all[i];
                if (t == null) continue;
                if (string.Equals(t.name, "root_JNT", StringComparison.Ordinal))
                {
                    fallbackRootJnt ??= t;
                    var hipsChild = t.Find(hipsBoneName);
                    if (hipsChild != null)
                        return t;
                }
                else if (string.Equals(t.name, hipsBoneName, StringComparison.Ordinal) &&
                         t.parent != null &&
                         string.Equals(t.parent.name, "root_JNT", StringComparison.Ordinal))
                {
                    return t.parent;
                }
            }
            return fallbackRootJnt;
        }
    }
}
