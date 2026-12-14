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
    // Native skeleton animation & 6DoF Bo Staff driver ported from TieShanKao's verified pipeline:
    // - Primary hook: MoonAnimator.OnAfterPlayableGraphEvaluated(float) Prefix
    // - Fallback hook: UpdateAnimations.Tick(ViewFrame) Postfix (guards against IL2CPP inlining)
    // Both execute after PlayableGraph evaluation and before RunPostprocessChain, MoonClothUpdate,
    // and SkinnedMeshRenderer skinning, so equipped armor and cloth follow natively.
    internal static unsafe class JadeStaffAnimator
    {
        private const float BlendInSeconds = 0.07f;
        private const float BlendOutSeconds = 0.12f;
        private const float SegmentCrossfadeSeconds = 0.04f;

        private static bool _hooksInstalled;
        private static int _actionCompIdx = -1;
        private static bool _hookSourceLogged;

        private static readonly Dictionary<IntPtr, HeroAnimState> StatesByHero = new();
        private static readonly List<JadeStaffWeaponVisual.EquippedHeroBinding> ScratchBindings = new();

        private sealed class RigBinding
        {
            internal IntPtr AvatarPtr;
            internal string ClipId = "";
            internal Transform? RootJnt;
            internal Transform? KickTrailJoint;
            internal Transform?[] Joints = Array.Empty<Transform?>();
            internal int MappedCount;
        }

        private sealed class HeroAnimState
        {
            internal IntPtr HeroPtr;
            internal IntPtr LastWeaponViewPtr;
            internal long LastActionGuid;
            internal int LastRequestId;
            internal int LastAppliedFrame = -1;
            internal bool ActiveLastFrame;

            internal RigBinding? Rig;
            internal Quat[] SampleBuffer = Array.Empty<Quat>();

            // Ultra-short 0.04s crossfade snapshot between consecutive custom clips (e.g. B2 -> B2124, Razor-Rang 1 -> 2).
            internal Quat[] PrevRotSnapshot = Array.Empty<Quat>();
            internal Vec3 PrevHipsSnapshot;
            internal WeaponPose6DoF PrevWeaponSnapshot = WeaponPose6DoF.Hidden;
            internal bool HasCrossfadeSource;
            internal float CrossfadeElapsed;

            internal void EnsureBuffers(int boneCount)
            {
                if (SampleBuffer.Length < boneCount)
                    SampleBuffer = new Quat[boneCount];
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
            foreach (var state in StatesByHero.Values)
            {
                if (state.LastWeaponViewPtr != IntPtr.Zero)
                    JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(state.LastWeaponViewPtr);
            }
            StatesByHero.Clear();
            ScratchBindings.Clear();
            _actionCompIdx = -1;
            _hookSourceLogged = false;
        }

        private static void OnAfterPlayableGraphEvaluatedPrefix(MoonAnimator __instance, float __0)
        {
            if (!JadeStaffMod.IsEnabled || __instance == null) return;
            try
            {
                IntPtr animPtr = __instance.Pointer;
                if (animPtr == IntPtr.Zero) return;
                if (!JadeStaffWeaponVisual.TryGetEquippedBindingForAnimator(animPtr, out var hero, out var weapon))
                    return;

                EvaluateHero(hero, weapon, __0, viaPrimary: true);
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
                JadeStaffWeaponVisual.CopyActiveBindings(ScratchBindings);
                if (ScratchBindings.Count == 0) return;

                float dt = Time.deltaTime;
                for (int i = 0; i < ScratchBindings.Count; ++i)
                {
                    var binding = ScratchBindings[i];
                    if (binding.Hero == null || binding.Weapon == null) continue;
                    EvaluateHero(binding.Hero, binding.Weapon, dt, viaPrimary: false);
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("animator-fallback", e);
            }
        }

        private static void EvaluateHero(HeroView hero, HeroWeaponView weaponView, float deltaTime, bool viaPrimary)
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
            state.LastAppliedFrame = frameCount;

            IntPtr weaponPtr = weaponView != null ? weaponView.Pointer : IntPtr.Zero;
            if (weaponPtr != IntPtr.Zero)
                state.LastWeaponViewPtr = weaponPtr;

            if (hero.IsDead || hero.IsUsedOnCinematic || !TryReadActiveCustomAction(hero, out long actionGuid, out int reqId, out float actionTimeSec, out string clipId))
            {
                if (state.ActiveLastFrame)
                    ReleaseActiveState(state, weaponPtr);
                return;
            }

            if (!JadeStaffAssets.TryGetMotionClip(clipId, out var clip) || clip == null || clip.BoneNames.Length == 0)
            {
                if (state.ActiveLastFrame)
                    ReleaseActiveState(state, weaponPtr);
                return;
            }

            var avatar = hero.AvatarView;
            if (avatar == null || !avatar.gameObject.activeInHierarchy)
            {
                if (state.ActiveLastFrame)
                    ReleaseActiveState(state, weaponPtr);
                return;
            }

            var rig = ResolveRigBinding(avatar, clip, state);
            if (rig == null || rig.MappedCount == 0 || rig.RootJnt == null)
            {
                if (state.ActiveLastFrame)
                    ReleaseActiveState(state, weaponPtr);
                return;
            }

            if (!_hookSourceLogged)
            {
                _hookSourceLogged = true;
                JadeStaffMod.Write("native animator active: source=" +
                    (viaPrimary ? "OnAfterPlayableGraphEvaluated" : "UpdateAnimations.Tick-fallback") +
                    " clip=" + clip.ClipId + " mappedBones=" + rig.MappedCount + "/" + clip.BoneNames.Length +
                    " weaponTrack=" + clip.HasWeaponTrack);
            }

            int boneCount = clip.BoneNames.Length;
            state.EnsureBuffers(boneCount);

            // Detect direct segment-to-segment transition (e.g. B2 -> B2124 or Razor-Rang 1 -> Razor-Rang 2)
            // and run an ultra-short 0.04s pose crossfade instead of dipping back to vanilla idle.
            bool actionChanged = actionGuid != state.LastActionGuid || reqId != state.LastRequestId;
            if (actionChanged)
            {
                if (state.ActiveLastFrame && state.Rig != null && state.Rig.AvatarPtr == avatar.Pointer)
                {
                    CaptureCurrentJointsAsCrossfadeSource(rig, state);
                    state.HasCrossfadeSource = true;
                    state.CrossfadeElapsed = 0f;
                }
                else
                {
                    state.HasCrossfadeSource = false;
                    state.CrossfadeElapsed = 0f;
                }

                state.LastActionGuid = actionGuid;
                state.LastRequestId = reqId;
            }

            clip.Sample(
                actionTimeSec,
                state.SampleBuffer,
                out Vec3 hipsPos,
                out _,
                out _,
                out WeaponPose6DoF weaponPose);

            float duration = clip.DurationSeconds;
            float clampedTime = System.Math.Clamp(actionTimeSec, 0f, duration);
            float inWeight = state.HasCrossfadeSource
                ? 1.0f
                : (BlendInSeconds > 1e-4f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(clampedTime / BlendInSeconds)) : 1.0f);
            float remaining = MathF.Max(0f, duration - clampedTime);
            float outWeight = BlendOutSeconds > 1e-4f
                ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(remaining / BlendOutSeconds))
                : 1.0f;
            float weight = MathF.Min(inWeight, outWeight);

            if (state.HasCrossfadeSource)
            {
                float safeDt = float.IsFinite(deltaTime) && deltaTime > 0f ? MathF.Min(deltaTime, 0.05f) : (1f / 60f);
                state.CrossfadeElapsed += safeDt;
                float xfT = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(state.CrossfadeElapsed / SegmentCrossfadeSeconds));
                if (xfT < 0.999f)
                {
                    hipsPos = Vec3.Lerp(state.PrevHipsSnapshot, hipsPos, xfT);
                    for (int i = 0; i < boneCount; ++i)
                        state.SampleBuffer[i] = Quat.Slerp(state.PrevRotSnapshot[i], state.SampleBuffer[i], xfT);
                    if (clip.HasWeaponTrack && state.PrevWeaponSnapshot.Visible)
                        weaponPose = WeaponPose6DoF.Lerp(state.PrevWeaponSnapshot, weaponPose, xfT);
                }
                else
                {
                    state.HasCrossfadeSource = false;
                }
            }

            // Write pelvis localPosition and all mapped joint localRotations under root_JNT.
            Transform? hipsTf = rig.Joints[0];
            if (hipsTf != null)
            {
                Vector3 targetHips = new Vector3(hipsPos.X, hipsPos.Y, hipsPos.Z);
                hipsTf.localPosition = weight >= 0.999f
                    ? targetHips
                    : Vector3.Lerp(hipsTf.localPosition, targetHips, weight);
            }

            for (int i = 0; i < boneCount; ++i)
            {
                Transform? joint = rig.Joints[i];
                if (joint == null) continue;
                Quat q = state.SampleBuffer[i];
                var targetRot = new Quaternion(q.X, q.Y, q.Z, q.W);
                joint.localRotation = weight >= 0.999f
                    ? targetRot
                    : Quaternion.Slerp(joint.localRotation, targetRot, weight);
            }

            // Drive Bo Staff 6DoF transform relative to root_JNT when the clip provides a WeaponTrack,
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

                if (clip.HasWeaponTrack)
                {
                    JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                        weaponPtr, rig.RootJnt, weaponPose, weight, actionGuid, kickDashPos);
                    state.PrevWeaponSnapshot = weaponPose;
                }
                else if (actionGuid == JadeStaffPolicy.ActionRunShadowKickGuid ||
                         JadeStaffPolicy.IsJadeRazorRangActionGuid(actionGuid))
                {
                    JadeStaffWeaponVisual.ApplyAnimatorWeaponPose(
                        weaponPtr, rig.RootJnt, WeaponPose6DoF.Hidden, weight, actionGuid, kickDashPos);
                    state.PrevWeaponSnapshot = WeaponPose6DoF.Hidden;
                }
                else
                {
                    JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(weaponPtr);
                    state.PrevWeaponSnapshot = WeaponPose6DoF.Hidden;
                }
            }

            state.ActiveLastFrame = true;
        }

        private static void ReleaseActiveState(HeroAnimState state, IntPtr currentWeaponPtr)
        {
            state.ActiveLastFrame = false;
            state.HasCrossfadeSource = false;
            state.LastActionGuid = 0;
            state.LastRequestId = 0;

            IntPtr ptr = currentWeaponPtr != IntPtr.Zero ? currentWeaponPtr : state.LastWeaponViewPtr;
            if (ptr != IntPtr.Zero)
                JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(ptr);
        }

        private static void CaptureCurrentJointsAsCrossfadeSource(RigBinding rig, HeroAnimState state)
        {
            int n = System.Math.Min(rig.Joints.Length, state.PrevRotSnapshot.Length);
            if (n > 0 && rig.Joints[0] != null)
            {
                Vector3 p = rig.Joints[0]!.localPosition;
                state.PrevHipsSnapshot = new Vec3(p.x, p.y, p.z);
            }
            for (int i = 0; i < n; ++i)
            {
                Transform? j = rig.Joints[i];
                if (j != null)
                {
                    Quaternion r = j.localRotation;
                    state.PrevRotSnapshot[i] = new Quat(r.x, r.y, r.z, r.w).Normalized();
                }
                else
                {
                    state.PrevRotSnapshot[i] = Quat.Identity;
                }
            }
        }

        private static bool TryReadActiveCustomAction(
            HeroView hero,
            out long actionGuid,
            out int reqId,
            out float actionTimeSec,
            out string clipId)
        {
            actionGuid = 0;
            reqId = 0;
            actionTimeSec = 0f;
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
            if (!JadeStaffPolicy.TryGetClipIdForActionGuid(actionGuid, out clipId))
                return false;

            reqId = ((int*)&ac->CurrentExecutionRequestId)[ActionComponent.ActionLayer];
            actionTimeSec = (float)(ac->ActionCtx.Time.RawValue / (double)JadeStaffPolicy.RawFpOne);
            return true;
        }

        private static RigBinding? ResolveRigBinding(CharacterViewAvatar avatar, JadeMotionClip clip, HeroAnimState state)
        {
            IntPtr avatarPtr = avatar.Pointer;
            if (state.Rig != null &&
                state.Rig.AvatarPtr == avatarPtr &&
                string.Equals(state.Rig.ClipId, clip.ClipId, StringComparison.Ordinal) &&
                state.Rig.RootJnt != null)
            {
                return state.Rig;
            }

            var tree = avatar.SkeletonGroup != null ? avatar.SkeletonGroup.transform : avatar.transform;
            if (tree == null) return null;

            var byName = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var allTransforms = tree.GetComponentsInChildren<Transform>(true);
            if (allTransforms != null)
            {
                for (int i = 0; i < allTransforms.Length; ++i)
                {
                    var t = allTransforms[i];
                    if (t != null && !string.IsNullOrEmpty(t.name))
                        byName.TryAdd(t.name, t);
                }
            }
            if (avatar.transform != null && avatar.transform.Pointer != tree.Pointer)
            {
                var avatarTransforms = avatar.transform.GetComponentsInChildren<Transform>(true);
                if (avatarTransforms != null)
                {
                    for (int i = 0; i < avatarTransforms.Length; ++i)
                    {
                        var t = avatarTransforms[i];
                        if (t != null && !string.IsNullOrEmpty(t.name))
                            byName.TryAdd(t.name, t);
                    }
                }
            }

            int n = clip.BoneNames.Length;
            var joints = new Transform?[n];
            int mapped = 0;
            for (int i = 0; i < n; ++i)
            {
                string key = clip.BoneNames[i];
                if (byName.TryGetValue(key, out var joint) && joint != null)
                {
                    joints[i] = joint;
                    ++mapped;
                }
            }

            Transform? rootJnt = joints[0]?.parent;
            if (rootJnt == null && byName.TryGetValue("root_JNT", out var foundRoot))
                rootJnt = foundRoot;
            if (rootJnt == null)
                rootJnt = tree;

            // Only keep joints belonging to the same skeleton root.
            for (int i = 1; i < n; ++i)
            {
                if (joints[i] != null && !joints[i]!.IsChildOf(rootJnt))
                {
                    joints[i] = null;
                    --mapped;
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
                ClipId = clip.ClipId,
                RootJnt = rootJnt,
                KickTrailJoint = kickTrailJoint,
                Joints = joints,
                MappedCount = mapped,
            };
            state.Rig = rig;
            return rig;
        }
    }
}
