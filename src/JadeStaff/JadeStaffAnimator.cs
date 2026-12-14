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
    // Native skeleton animation, 6DoF Bo Staff driver, and synchronized MK11 audio trigger:
    // - Primary hook: MoonAnimator.OnAfterPlayableGraphEvaluated(float) Prefix
    // - Fallback hook: UpdateAnimations.Tick(ViewFrame) Postfix (guards against IL2CPP inlining)
    // Both execute after PlayableGraph evaluation and before RunPostprocessChain, MoonClothUpdate,
    // and SkinnedMeshRenderer skinning, so equipped armor and cloth follow natively.
    // Defense-in-depth: resolves HeroView directly from MoonAnimator (never solely reliant on HeroWeaponView).
    internal static unsafe class JadeStaffAnimator
    {
        private const float BlendInSeconds = 0.06f;
        private const float BlendOutSeconds = 0.11f;
        private const float SegmentCrossfadeSeconds = 0.04f;
        private const int MaxCachedAnimators = 256;

        private static bool _hooksInstalled;
        private static int _actionCompIdx = -1;

        private static readonly Dictionary<IntPtr, HeroAnimState> StatesByHero = new();
        private static readonly Dictionary<IntPtr, HeroView?> HeroByAnimatorCache = new();
        private static readonly Dictionary<IntPtr, HeroView> KnownHeroes = new();
        private static readonly HashSet<string> LoggedClips = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<JadeStaffWeaponVisual.EquippedHeroBinding> ScratchBindings = new();

        private readonly record struct AudioTrigger(int Frame, string CueKey, float Volume);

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

            // Cache of the actual last .jmotion pose written by us (not PlayableGraph's reset pose!)
            internal Quat[] LastAppliedRots = Array.Empty<Quat>();
            internal Vec3 LastAppliedHips;
            internal bool HasLastAppliedPose;

            // Ultra-short 0.04s crossfade snapshot between consecutive custom clips (e.g. B2 -> B2124, Razor-Rang 1 -> 2).
            internal Quat[] PrevRotSnapshot = Array.Empty<Quat>();
            internal Vec3 PrevHipsSnapshot;
            internal WeaponPose6DoF PrevWeaponSnapshot = WeaponPose6DoF.Hidden;
            internal bool HasCrossfadeSource;
            internal float CrossfadeElapsed;

            // Synchronized MK11 SFX trigger cursor (prevents double-play, resets on new action or rollback).
            internal int LastAudioFrame = -1;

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
            state.LastAppliedFrame = frameCount;

            IntPtr weaponPtr = weaponView != null ? weaponView.Pointer : IntPtr.Zero;
            if (weaponPtr != IntPtr.Zero)
                state.LastWeaponViewPtr = weaponPtr;

            if (hero.IsDead || hero.IsUsedOnCinematic ||
                !TryReadActiveCustomAction(hero, out long actionGuid, out int reqId, out float actionTimeSec, out string clipId))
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

            // Detect direct segment-to-segment transition (e.g. B2 -> B2124 or Razor-Rang 1 -> Razor-Rang 2)
            // and crossfade from our cached LastApplied pose (never from PlayableGraph's reset idle pose!).
            bool actionChanged = actionGuid != state.LastActionGuid || reqId != state.LastRequestId;
            if (actionChanged)
            {
                if (state.ActiveLastFrame && state.HasLastAppliedPose && state.Rig != null && state.Rig.AvatarPtr == avatar.Pointer)
                {
                    state.PrevHipsSnapshot = state.LastAppliedHips;
                    int copyLen = System.Math.Min(boneCount, state.LastAppliedRots.Length);
                    for (int i = 0; i < copyLen; ++i)
                        state.PrevRotSnapshot[i] = state.LastAppliedRots[i];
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
                state.LastAudioFrame = -1;
            }

            // Trigger synchronized MK11 SFX cues at calibrated action frames (based on Quantum ActionCtx.Time).
            int clipFrame = (int)MathF.Floor(MathF.Max(0f, actionTimeSec * clip.FrameRate));
            if (clipFrame < state.LastAudioFrame)
                state.LastAudioFrame = clipFrame - 1; // Quantum predicted-frame rollback protection
            TriggerSynchronizedAudioCues(actionGuid, state.LastAudioFrame, clipFrame);
            state.LastAudioFrame = clipFrame;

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

            // Write pelvis localPosition and all mapped joint localRotations under root_JNT,
            // and snapshot the actual final pose written for seamless inter-segment crossfades.
            Transform? hipsTf = rig.Joints[0];
            if (hipsTf != null)
            {
                Vector3 targetHips = new Vector3(hipsPos.X, hipsPos.Y, hipsPos.Z);
                Vector3 finalHips = weight >= 0.999f
                    ? targetHips
                    : Vector3.Lerp(hipsTf.localPosition, targetHips, weight);
                hipsTf.localPosition = finalHips;
                state.LastAppliedHips = new Vec3(finalHips.x, finalHips.y, finalHips.z);
            }

            for (int i = 0; i < boneCount; ++i)
            {
                Transform? joint = rig.Joints[i];
                if (joint == null)
                {
                    state.LastAppliedRots[i] = state.SampleBuffer[i];
                    continue;
                }
                Quat q = state.SampleBuffer[i];
                var targetRot = new Quaternion(q.X, q.Y, q.Z, q.W);
                Quaternion finalRot = weight >= 0.999f
                    ? targetRot
                    : Quaternion.Slerp(joint.localRotation, targetRot, weight);
                joint.localRotation = finalRot;
                state.LastAppliedRots[i] = new Quat(finalRot.x, finalRot.y, finalRot.z, finalRot.w).Normalized();
            }
            state.HasLastAppliedPose = true;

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
            state.HasLastAppliedPose = false;
            state.LastActionGuid = 0;
            state.LastRequestId = 0;
            state.LastAudioFrame = -1;

            IntPtr ptr = currentWeaponPtr != IntPtr.Zero ? currentWeaponPtr : state.LastWeaponViewPtr;
            if (ptr != IntPtr.Zero)
                JadeStaffWeaponVisual.ReleaseAnimatorWeaponPose(ptr);
        }

        private static void TriggerSynchronizedAudioCues(long actionGuid, int prevFrame, int curFrame)
        {
            if (JadeStaffAudio.LoadedCueCount == 0 || curFrame <= prevFrame)
                return;

            ReadOnlySpan<AudioTrigger> triggers = GetAudioTriggersForAction(actionGuid);
            for (int i = 0; i < triggers.Length; ++i)
            {
                var tr = triggers[i];
                if (tr.Frame > prevFrame && tr.Frame <= curFrame)
                    JadeStaffAudio.PlayCue(tr.CueKey, tr.Volume);
            }
        }

        private static readonly AudioTrigger[] AudioB2 =
        {
            new(9, JadeStaffAudio.CueWhooshLight, 0.90f),
            new(16, JadeStaffAudio.CueGrunt1, 0.78f),
            new(17, JadeStaffAudio.CueWhooshLight, 0.95f),
            new(28, JadeStaffAudio.CueWhooshHeavy, 1.00f),
        };

        private static readonly AudioTrigger[] AudioB2124 =
        {
            new(26, JadeStaffAudio.CueWhooshHeavy, 0.95f),
            new(43, JadeStaffAudio.CueWhooshHeavy, 1.00f),
            new(60, JadeStaffAudio.CueGrunt2, 0.85f),
            new(61, JadeStaffAudio.CueWhooshHeavy, 1.05f),
            new(78, JadeStaffAudio.CueSlam, 1.00f),
        };

        private static readonly AudioTrigger[] AudioShadowKick =
        {
            new(6, JadeStaffAudio.CueGrunt1, 0.85f),
            new(8, JadeStaffAudio.CueShadowKick, 1.05f),
        };

        private static readonly AudioTrigger[] AudioRollTrip =
        {
            new(8, JadeStaffAudio.CueWhooshLight, 0.90f),
            new(19, JadeStaffAudio.CueGrunt1, 0.75f),
            new(20, JadeStaffAudio.CueWhooshHeavy, 0.95f),
        };

        private static readonly AudioTrigger[] AudioQuickstep =
        {
            new(7, JadeStaffAudio.CueGrunt1, 0.72f),
            new(8, JadeStaffAudio.CueWhooshLight, 0.95f),
        };

        private static readonly AudioTrigger[] AudioChargeD2 =
        {
            new(4, JadeStaffAudio.CueGrunt2, 0.90f),
            new(5, JadeStaffAudio.CueWhooshHeavy, 1.10f),
        };

        private static readonly AudioTrigger[] AudioSlam =
        {
            new(10, JadeStaffAudio.CueGrunt2, 0.90f),
            new(11, JadeStaffAudio.CueWhooshHeavy, 0.95f),
            new(18, JadeStaffAudio.CueSlam, 1.15f),
        };

        private static readonly AudioTrigger[] AudioParry =
        {
            new(4, JadeStaffAudio.CueSpin, 0.95f),
        };

        private static readonly AudioTrigger[] AudioRazorRang1 =
        {
            new(15, JadeStaffAudio.CueGrunt1, 0.82f),
            new(17, JadeStaffAudio.CueGlaiveThrow, 1.00f),
            new(20, JadeStaffAudio.CueGlaiveSpin, 0.85f),
        };

        private static readonly AudioTrigger[] AudioRazorRang2 =
        {
            new(24, JadeStaffAudio.CueGrunt2, 0.88f),
            new(28, JadeStaffAudio.CueGlaiveThrow, 1.05f),
            new(31, JadeStaffAudio.CueGlaiveSpin, 0.90f),
        };

        private static readonly AudioTrigger[] AudioSpinningBo =
        {
            new(6, JadeStaffAudio.CueGrunt1, 0.85f),
            new(7, JadeStaffAudio.CueSpin, 1.00f),
            new(22, JadeStaffAudio.CueSpin, 1.00f),
            new(38, JadeStaffAudio.CueGrunt2, 0.88f),
            new(39, JadeStaffAudio.CueWhooshHeavy, 1.05f),
        };

        private static ReadOnlySpan<AudioTrigger> GetAudioTriggersForAction(long actionGuid) => actionGuid switch
        {
            JadeStaffPolicy.ActionJadeB2Guid => AudioB2,
            JadeStaffPolicy.ActionJadeB2124Guid => AudioB2124,
            JadeStaffPolicy.ActionRunShadowKickGuid => AudioShadowKick,
            JadeStaffPolicy.ActionRollTripGuid => AudioRollTrip,
            JadeStaffPolicy.ActionQuickstepStrikeGuid => AudioQuickstep,
            JadeStaffPolicy.ActionChargeD2Guid => AudioChargeD2,
            JadeStaffPolicy.ActionPlungeSlamGuid => AudioSlam,
            JadeStaffPolicy.ActionRuneStaffSlamGuid => AudioSlam,
            JadeStaffPolicy.ActionParryGuid => AudioParry,
            JadeStaffPolicy.ActionRazorRang1Guid => AudioRazorRang1,
            JadeStaffPolicy.ActionRazorRang2Guid => AudioRazorRang2,
            JadeStaffPolicy.ActionRuneSpinningBoGuid => AudioSpinningBo,
            _ => ReadOnlySpan<AudioTrigger>.Empty,
        };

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

        // Strict TieShanKao-style rig binding: locate the primary root_JNT under SkeletonGroup
        // (verified as direct parent of spineC1_mainJoint1_JNT) and bind joints strictly within its subtree
        // so attached armor/costume rigs with duplicate bone names can never hijack transforms.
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

            string hipsName = clip.BoneNames[0];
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

            int n = clip.BoneNames.Length;
            var joints = new Transform?[n];
            int mapped = 0;
            for (int i = 0; i < n; ++i)
            {
                string key = clip.BoneNames[i];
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
                ClipId = clip.ClipId,
                RootJnt = primaryRootJnt,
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
