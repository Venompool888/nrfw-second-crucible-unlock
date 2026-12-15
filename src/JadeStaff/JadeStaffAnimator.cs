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
        private const float BlendOutSeconds = 0.11f;
        private const int MaxCachedAnimators = 256;

        private static bool _hooksInstalled;
        private static int _actionCompIdx = -1;

        private static readonly Dictionary<IntPtr, HeroAnimState> StatesByHero = new();
        private static readonly Dictionary<IntPtr, HeroView?> HeroByAnimatorCache = new();
        private static readonly Dictionary<IntPtr, HeroView> KnownHeroes = new();
        private static readonly HashSet<string> LoggedClips = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<JadeStaffWeaponVisual.EquippedHeroBinding> ScratchBindings = new();
        // Only the hips are required to locate the skeleton before the first combat clip.
        private static readonly string[] CarryRoot = { "spineC1_mainJoint1_JNT" };

        private sealed class RigBinding
        {
            internal IntPtr AvatarPtr;
            internal string[] BoneNames = Array.Empty<string>();
            internal Transform? RootJnt;
            internal Transform? KickTrailJoint;
            internal JadeCarryRig? Carry;
            internal Transform?[] Joints = Array.Empty<Transform?>();
            internal int MappedCount;
        }

        private sealed class HeroAnimState
        {
            internal IntPtr HeroPtr;
            internal IntPtr LastWeaponViewPtr;
            internal JadeCueCursor Cues;
            internal bool DrivingWeapon;
            internal int LastAppliedFrame = -1;
            internal bool ActiveLastFrame;
            internal bool Carrying;
            internal JadeCarryMotion Motion;

            internal RigBinding? Rig;
            internal Quat[] SampleBuffer = Array.Empty<Quat>();

            // Cache of the actual last .jmotion pose written by us (not PlayableGraph's reset pose!)
            internal Quat[] LastAppliedRots = Array.Empty<Quat>();
            internal Vec3 LastAppliedHips;
            internal bool HasLastAppliedPose;

            // Snapshot transitions use the last displayed pose. B1 can also finish its return stroke.
            internal JadeMotionClip? LastClip;
            internal float LastClipTime;
            internal Quat[] PrevRotSnapshot = Array.Empty<Quat>();
            internal Vec3 PrevHipsSnapshot;
            internal WeaponPose6DoF LastAppliedWeapon = WeaponPose6DoF.Hidden;
            internal readonly JadePoseBlend Blend = new();
            internal JadeStaffReach StaffReach;
            internal bool HasCrossfadeSource;
            internal bool AlignedStart;
            internal float LastWeight;

            internal void Snapshot(int count, float resumeSeconds = 0)
            {
                PrevHipsSnapshot = LastAppliedHips;
                Array.Copy(LastAppliedRots, PrevRotSnapshot, count);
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
                            KnownHeroes.Remove(deadPtr);
                            StatesByHero.Remove(deadPtr);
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
            if (hero == null || !hero.gameObject.activeInHierarchy || !hero.IsBoundToEntity)
                return;

            IntPtr heroPtr = hero.Pointer;
            if (heroPtr == IntPtr.Zero) return;

            int frameCount = Time.frameCount;
            if (!StatesByHero.TryGetValue(heroPtr, out var state))
            {
                state = new HeroAnimState { HeroPtr = heroPtr };
                StatesByHero[heroPtr] = state;
            }

            if (state.LastAppliedFrame == frameCount)
                return;
            IntPtr weaponPtr = weaponView != null ? weaponView.Pointer : IntPtr.Zero;
            if ((state.ActiveLastFrame || state.Carrying) &&
                (frameCount != state.LastAppliedFrame + 1 || state.LastWeaponViewPtr != weaponPtr))
                InvalidatePose(state);
            state.LastAppliedFrame = frameCount;
            state.LastWeaponViewPtr = weaponPtr;

            if (hero.IsDead || hero.IsUsedOnCinematic)
            {
                if (state.Cues.Action != 0) ReleaseActiveState(state);
                else if (state.Carrying) InvalidatePose(state);
                return;
            }

            bool equipped = JadeStaffWeaponVisual.IsEquippedStaff(hero, weaponPtr) && !hero.IsInteracting;
            if (!TryReadActiveCustomAction(hero, equipped, out bool ground, out long actionGuid, out int reqId,
                    out float actionTimeSec, out bool holdingInput, out string clipId, out int tick, out float alpha))
            {
                if (state.Cues.Action != 0)
                {
                    if (state.ActiveLastFrame && FadeToNative(hero, state, deltaTime, ground)) return;
                    ReleaseActiveState(state, keepCarry: ground);
                }
                if (ground && TryCarry(hero, state, deltaTime)) return;
                if (state.Carrying) InvalidatePose(state);
                return;
            }

            if (!JadeStaffAssets.TryGetMotionClip(clipId, out var clip) || clip == null || clip.BoneNames.Length == 0)
            {
                if (state.Cues.Action != 0)
                    ReleaseActiveState(state);
                else if (state.Carrying) InvalidatePose(state);
                return;
            }

            var avatar = hero.AvatarView;
            if (avatar == null || !avatar.gameObject.activeInHierarchy)
            {
                // The execution is still live during a transient avatar rebuild.
                if (state.ActiveLastFrame || state.Carrying) InvalidatePose(state);
                return;
            }

            var previousRig = state.Rig;
            var rig = ResolveRigBinding(avatar, clip.BoneNames, state);
            if (rig == null || rig.MappedCount == 0 || rig.RootJnt == null)
            {
                if (state.ActiveLastFrame || state.Carrying) InvalidatePose(state);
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
            long prevActionGuid = state.Cues.Action;
            bool actionChanged = state.Cues.Advance(actionGuid, reqId, clipFrame, out int previousFrame);
            if (actionChanged || state.Blend.Releasing || !state.ActiveLastFrame)
            {
                state.StaffReach = ReadStaffReach(clip.StudioTiming);
                state.HasCrossfadeSource = state.ActiveLastFrame && state.HasLastAppliedPose;
                bool joined = studio != null && !state.Blend.Releasing && state.LastClip?.StudioTiming is { Studio: { } prior } previous &&
                    prior.Start + previous.NextAttackStartFrame == studio.Start &&
                    System.Math.Abs(state.LastClipTime * 60 - previous.NextAttackStartFrame) <= 3;
                state.AlignedStart = state.HasCrossfadeSource && actionChanged &&
                    (joined || JadePoseBlend.MatchesStart(clip, state.LastAppliedHips, state.LastAppliedRots, state.LastAppliedWeapon));
                if (state.HasCrossfadeSource)
                {
                    bool followB1 = actionChanged && !state.Blend.Releasing && state.LastWeight >= 0.999f &&
                        prevActionGuid == JadeStaffPolicy.ActionJadeB1Guid && actionGuid == JadeStaffPolicy.ActionJadeB2Guid;
                    state.Snapshot(boneCount, actionChanged ? 0 : actionTimeSec);
                    if (studio == null && followB1 && !state.AlignedStart && state.LastClip != null)
                        state.Blend.ContinueB1(state.LastClip, state.LastClipTime);
                }
                else
                    state.Blend.Begin(WeaponPose6DoF.Hidden);
            }
            if (actionChanged)
                JadeStaffAudio.OnActionChanged(hero, weaponView, prevActionGuid, actionGuid, reqId);
            if (clipFrame > previousFrame)
                JadeStaffAudio.TriggerActionFrameEvents(hero, weaponView, actionGuid, reqId, previousFrame, clipFrame,
                    holdingInput, clip.StudioTiming);

            float renderTime = state.Blend.SampleTime(tick, actionTimeSec, alpha);
            float poseTime = state.Blend.TargetPoseTime(renderTime);
            clip.Sample(
                poseTime,
                state.SampleBuffer,
                out Vec3 hipsPos,
                out _,
                out _,
                out WeaponPose6DoF weaponPose);
            if (studio != null)
                weaponPose = state.StaffReach.Apply(weaponPose, poseTime * clip.FrameRate,
                    state.Blend.Source.Visible && state.Blend.Source.LocalScale.Z <= 0.48f);
            if (studio == null && clip.HasWeaponTrack && weaponPose.Visible)
                weaponPose = weaponPose with
                {
                    LocalRotation = JadePoseBlend.StaffRotation(clip.WeaponTrack, poseTime * clip.FrameRate)
                };

            float duration = clip.DurationSeconds;
            float clampedTime = System.Math.Clamp(renderTime, 0f, duration);
            // The rear grip has farther to travel than the native socket. Use the existing
            // eight-frame opener handoff, finishing before the f11 hold decision.
            float inWeight = state.HasCrossfadeSource
                ? 1.0f
                : state.Carrying && actionGuid == JadeStaffPolicy.ActionJadeB1Guid
                    ? state.Blend.Weight(clampedTime, actionGuid)
                    : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(clampedTime / BlendInSeconds));
            float remaining = MathF.Max(0f, duration - clampedTime);
            float outWeight = BlendOutSeconds > 1e-4f
                ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(remaining / BlendOutSeconds))
                : 1.0f;
            float weight = MathF.Min(inWeight, outWeight);

            if (state.HasCrossfadeSource && !state.AlignedStart)
            {
                float xfT = state.Blend.Weight(clampedTime, actionGuid);
                if (xfT < 0.999f)
                {
                    state.Blend.SampleFollowThrough(clampedTime, state.PrevRotSnapshot, ref state.PrevHipsSnapshot);
                    hipsPos = Vec3.Lerp(state.PrevHipsSnapshot, hipsPos, xfT);
                    for (int i = 0; i < boneCount; ++i)
                        state.SampleBuffer[i] = JadePoseBlend.BlendRotation(state.PrevRotSnapshot[i],
                            state.SampleBuffer[i], state.LastAppliedRots[i], xfT);
                    weaponPose = state.Blend.BlendStaff(weaponPose, xfT, state.LastAppliedWeapon.LocalRotation);
                }
                else
                {
                    state.HasCrossfadeSource = false;
                }
            }

            // Use the same base for both the arms and the prop at either end of an action.
            // A fully weighted combat frame (including queued attacks) bypasses carry entirely.
            var carry = equipped && weight < 0.999f && (state.Carrying || outWeight < 0.999f)
                ? rig.Carry?.Write(ref state.Motion, deltaTime, hero.CurrentLinearSpeed, 1 - weight)
                : null;
            state.Carrying = carry.HasValue;
            WriteBody(state, rig, hipsPos, state.SampleBuffer, weight);

            // Drive Bo Staff 6DoF transform directly under root_JNT when the clip provides a WeaponTrack,
            // and feed move-specific emerald VFX (Spinning Bo, Charge D2, Staff Slam, Shadow Kick dash trail).
            if (weaponPtr != IntPtr.Zero)
            {
                Vector3? kickDashPos = null;
                if (actionGuid == JadeStaffPolicy.ActionRunShadowKickGuid)
                {
                    Transform? kickTf = rig.KickTrailJoint ?? rig.Joints[0];
                    if (kickTf != null)
                        kickDashPos = kickTf.position;
                }

                state.DrivingWeapon = clip.HasWeaponTrack || actionGuid == JadeStaffPolicy.ActionRunShadowKickGuid ||
                    JadeStaffPolicy.IsJadeRazorRangActionGuid(actionGuid);
                if (state.DrivingWeapon)
                {
                    state.LastAppliedWeapon = JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                        weaponPtr, rig.RootJnt, weaponPose, weight, actionGuid, kickDashPos, carry);
                }
                else
                {
                    JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(weaponPtr);
                    state.LastAppliedWeapon = WeaponPose6DoF.Hidden;
                }
            }

            state.LastClip = clip;
            state.LastClipTime = clampedTime;
            state.ActiveLastFrame = true;
        }

        // Snapshot contact bounds once per execution. Live edits are published between actions.
        private static JadeStaffReach ReadStaffReach(JadeActionTimingSpec? spec)
        {
            var reach = JadeStaffReach.From(spec);
            if (spec?.Studio == null || !JadeStaffRegistry.TryGetRegisteredAction(spec.ActionGuid, out var action))
                return reach;
            var colliders = action.TimelineData?.WeaponColliders;
            if (colliders == null) return reach;
            const float framesPerRaw = JadeStaffPolicy.TargetFramerate / (float)JadeStaffPolicy.RawFpOne;
            for (int i = 0; i < colliders.Count; i++)
            {
                var col = colliders[i];
                if (col == null || col.ColliderIdRef.Id.Value == JadeStaffPolicy.FootColliderIdGuid) continue;
                reach = reach.Include(MathF.Round(col.StartTime.RawValue * framesPerRaw),
                    MathF.Round(col.EndTime.RawValue * framesPerRaw));
            }
            return reach;
        }

        private static void WriteBody(HeroAnimState state, RigBinding rig, Vec3 hips, Quat[] rotations, float weight)
        {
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
            state.LastWeight = weight;
        }

        private static bool TryCarry(HeroView hero, HeroAnimState state, float deltaTime)
        {
            var avatar = hero.AvatarView;
            if (avatar == null || !avatar.gameObject.activeInHierarchy) return false;
            var rig = ResolveRigBinding(avatar, state.Rig?.BoneNames ?? CarryRoot, state);
            if (rig?.RootJnt == null || rig.Carry == null) return false;
            var pose = rig.Carry.Write(ref state.Motion, deltaTime, hero.CurrentLinearSpeed, 1);
            if (!pose.HasValue) return false;
            state.Carrying = JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                state.LastWeaponViewPtr, rig.RootJnt, pose.Value, 1).Visible;
            if (state.Carrying && LoggedClips.Add("ground-carry"))
                JadeStaffMod.Write("ground carry active: raised left hand, rear right grip, native footfalls");
            return state.Carrying;
        }

        private static bool FadeToNative(HeroView hero, HeroAnimState state, float deltaTime, bool ground)
        {
            var rig = state.Rig;
            var avatar = hero.AvatarView;
            if (rig == null || rig.RootJnt == null || avatar == null || rig.AvatarPtr != avatar.Pointer ||
                !avatar.gameObject.activeInHierarchy || state.LastWeight <= 0.001f || !state.HasLastAppliedPose)
                return false;

            if (!state.Blend.Releasing) state.Snapshot(rig.Joints.Length);
            float weight = state.Blend.ReleaseWeight(deltaTime);
            if (weight <= 0.001f) return false;

            var carry = ground ? rig.Carry?.Write(ref state.Motion, deltaTime, hero.CurrentLinearSpeed, 1 - weight) : null;
            state.Carrying = carry.HasValue;
            WriteBody(state, rig, state.PrevHipsSnapshot, state.PrevRotSnapshot, weight);
            // A hidden throw track still owns the renderer until this fade ends.
            if (state.LastWeaponViewPtr != IntPtr.Zero && state.DrivingWeapon)
                state.LastAppliedWeapon = JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                    state.LastWeaponViewPtr, rig.RootJnt, state.Blend.Source, weight, carry: carry);
            return true;
        }

        private static void ReleaseActiveState(HeroAnimState state, bool keepCarry = false)
        {
            InvalidatePose(state, keepCarry);
            state.Cues = default;
            JadeStaffAudio.OnActionReleased(state.HeroPtr);
        }

        private static void InvalidatePose(HeroAnimState state, bool keepCarry = false)
        {
            state.DrivingWeapon = false;
            state.ActiveLastFrame = false;
            state.HasCrossfadeSource = false;
            state.LastClip = null;
            state.HasLastAppliedPose = false;
            state.LastAppliedWeapon = WeaponPose6DoF.Hidden;
            // A completed fade already owns the prop. Don't reparent it to the halberd
            // socket for one frame or restart the stride filter at the end of recovery.
            if (keepCarry && state.Carrying) return;
            state.Carrying = false;
            state.Motion = default;
            if (state.LastWeaponViewPtr != IntPtr.Zero)
                JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(state.LastWeaponViewPtr);
        }

        private static bool TryReadActiveCustomAction(
            HeroView hero,
            bool equipped,
            out bool ground,
            out long actionGuid,
            out int reqId,
            out float actionTimeSec,
            out bool holdingInput,
            out string clipId,
            out int tick,
            out float alpha)
        {
            ground = false;
            tick = 0;
            alpha = 1;
            actionGuid = 0;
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
            // An unknown action is not idle. Exclude rolls, hit reactions, climbs, interaction,
            // swimming and balance beams. Do not infer movement from a missing frame or view.
            ground = equipped && actionGuid == 0 && ac->IsExecutingGroundMovement(frame);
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

            Transform? kickTrailJoint = null;
            if (!byName.TryGetValue("legR1_mainJoint3_JNT", out kickTrailJoint) || kickTrailJoint == null)
            {
                if (!byName.TryGetValue("legL1_mainJoint3_JNT", out kickTrailJoint) || kickTrailJoint == null)
                    kickTrailJoint = joints.Length > 0 ? joints[0] : null;
            }

            var rig = new RigBinding
            {
                AvatarPtr = avatarPtr,
                BoneNames = names,
                RootJnt = primaryRootJnt,
                Carry = primaryRootJnt.name == "root_JNT" && joints[0] != null
                    ? JadeCarryRig.Bind(primaryRootJnt, byName) : null,
                KickTrailJoint = kickTrailJoint,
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
