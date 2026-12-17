#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppMoon.Wwise.MoonWwiseTypes;
using Il2CppQuantum;
using UnityEngine;

namespace NRFWJadeStaff
{
    // Wwise spatial sound with optional local motion and confirmed contact accents.
    // - Gender-adaptive Cerim voice efforts via WwiseGlobalDefinitions.Instance.Voices.TimelineVoiceEvent
    //   using exact 4-arg Main.pck order: [VoiceGender, VocalizationType, VoiceCharacter, ArmorAccessoryMaterial]
    //   (automatically routes Male/Female voice, custom voice switch, and equipped HelmetFutz).
    // - Native Bo Staff / Halberd melee & special whooshes via MeleeActionEvent / MeleeSpecialsEvent
    //   using exact 3-arg Combat.pck order: [WeaponType, ActionEventId, AttackSpeed], plus direct
    //   Combat bank FireAndForget events.
    // - Independent projectile SoundHost audio for Razor-Rang orbit -> straight flight (max 2 concurrent,
    //   immediately stopped on early destruction/cleanup).
    // - Per-hero real-time anti-spam cooldowns and deduplication; Parry emits zero custom audio.
    internal static class JadeStaffAudio
    {
        // ---- Verified Main.pck VoiceEfforts (TimelineVoiceEvent) Switch IDs ----
        private const uint VoiceGenderMasculine = 3768336912u;
        private const uint VoiceGenderFeminine = 3842145012u;
        private const uint VoiceCharacterHeroFallback = 3196610217u;
        private const uint ArmorAccessoryHelmetFutz = 3527252591u;

        private const uint VocAttackLight = 4078968427u;
        private const uint VocAttackMedium = 3061393864u;
        private const uint VocAttackHeavy = 1691652110u;
        private const uint VocEffortLight = 1479036897u;
        private const uint VocEffortMedium = 1576624294u;
        private const uint VocEffortHeavy = 170257764u;
        private const uint VocJumpUpMedium = 3557205431u;

        // ---- Verified Combat.pck MeleeActions / MeleeSpecials Switch IDs ----
        // Exact 3-arg order verified against Combat.pck HIRC: [WeaponType, ActionEventId, AttackSpeed]
        private const uint WeaponStaff = 505510639u;    // WizardStaffMetal
        private const uint WeaponHalberd = 870806629u;  // Halberd

        private const uint SpeedNormal = 1160234136u;   // N
        private const uint SpeedFast = 2965380179u;     // F (default)

        // meleeAttackActions (MeleeActionEvent)
        private const uint ActSwipeHorizontal = 2360859813u; // AH
        private const uint ActSwipeVertical = 3251011563u;   // AV
        private const uint ActChargedSwipe = 157210879u;     // AC
        private const uint ActThrust = 2197345151u;          // AT
        private const uint ActPolearmSpin = 1605587167u;     // AP
        private const uint ActOverheadSpin = 3766571685u;    // AO
        private const uint ActChargeCompleteSwt = 1266779098u; // AComp

        // meleeSpecialActions (MeleeSpecialsEvent)
        private const uint SpPolearmSpin = 1691859344u;      // SP
        private const uint Sp2HMultiSpin = 3668800173u;      // SM
        private const uint Sp2HLeapSpin = 26880444u;         // SL

        // ---- Verified Combat.pck Direct FireAndForget Event IDs ----
        private const uint FireChargeWindUp = 1372570564u;              // armaSharedChargeWindUp
        private const uint FireKickFastHeavy = 4048930782u;             // FK: armaSharedKickFastHeavy
        private const uint FireForwardMotionSwt = 3966223071u;          // FM: armaSpecialsForwardMotionSwt
        private const uint FireFastSpinStutterWhoosh = 3079002572u;     // FS: armaSharedFastSpinStutterWhoosh
        private const uint FireWizardStaffImpactSlamDown = 4237366373u; // FD: armaWizardStaffImpactSpecialSlamDown
        private const uint FirePlungeImpactSwt = 202547804u;            // FP: armaSharedPlungeImpactSwt
        private const uint FireThrowAxeWhoosh = 2872074831u;            // FX: armaSharedThrowAxeWhoosh
        private const uint FireThrowKnifeWhoosh = 1738092796u;          // FT: armaSharedThrowKnifeWhoosh

        // ---- Hard Anti-Spam & Deduplication Rules (real-time unscaled seconds) ----
        private const float VoiceMinInterval = 0.58f;
        private const float HeavyVoiceMinInterval = 0.90f;
        private const float SameVoiceCooldown = 1.20f;
        private const float WeaponWhooshMinInterval = 0.085f;
        private const float SameImpactDedup = 0.120f;
        private const int MaxConcurrentProjectileSounds = 2;

        private enum WeaponChannel : byte
        {
            MeleeAction = 0,
            MeleeSpecial = 1,
            FireAndForget = 2,
        }

        private readonly record struct VoiceCue(int Frame, uint VocalizationId, bool IsHeavy);

        private readonly record struct WeaponCue(
            int Frame,
            WeaponChannel Channel,
            uint EventId,
            uint WeaponTypeId = WeaponStaff,
            uint SpeedId = SpeedFast,
            bool IsImpactClass = false);

        private readonly record struct ActiveProjectileSound(IntPtr ViewPtr, uint PlayingId);

        private sealed class HeroAudioState
        {
            internal long CurrentActionGuid;
            internal int CurrentReqId;
            internal int VoiceCountInAction;
            internal readonly JadeBeatPlayback Played = new();
            internal int MotionLogs;
            internal bool DeferredB2VoicePending;
            internal bool DeferredB2SwipePending;
            internal JadeChargeSound WindUp;
            internal int LastVoiceRequestId;

            internal float LastVoiceTime = -100f;
            internal bool LastVoiceWasHeavy;
            internal uint LastVoiceId;
            internal float LastSameVoiceTime = -100f;
            internal WwiseEventSystem.DialogueEventSoundHandle? LastVoiceHandle;
            internal bool LastVoiceWasFromB2;

            internal float LastWhooshTime = -100f;
            internal readonly Dictionary<uint, float> LastImpactTimes = new(8);
        }

        private static volatile bool _enabled = JadeStaffPolicy.DefaultEnableCustomWwiseAudio;
        private static volatile int _b2ThrustAudio = -1; // -1 follows the take, 0/1 are explicit live overrides
        private static bool _firstVoiceLogged;
        private static bool _firstVoiceEmptyLogged;
        private static bool _firstWeaponDlgLogged;
        private static bool _firstWeaponFireLogged;
        private static bool _firstProjectileOrbitLogged;
        private static bool _firstProjectileStraightLogged;

        private static readonly Dictionary<IntPtr, HeroAudioState> HeroStates = new();
        private static readonly List<ActiveProjectileSound> ActiveProjectileSounds = new(4);

        // Main-thread reusable IL2CPP argument buffers (zero per-swing GC allocation).
        private static Il2CppStructArray<uint>? _voiceArgs4;
        private static Il2CppStructArray<uint>? _weaponArgs3;

        // ---- Action Cue Tables (strictly calibrated to blueprint #117 Section 3) ----

        // B1 stays silent until the hold-to-charge decision has passed.
        private static readonly VoiceCue[] VoiceB1 =
        {
            new(12, VocAttackLight, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponB1 =
        {
            new(13, WeaponChannel.MeleeAction, ActThrust, WeaponStaff, SpeedFast),
        };

        private static readonly VoiceCue[] VoiceB2 =
        {
            new(10, VocAttackLight, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponB2 =
        {
            new(10, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponStaff, SpeedFast),
            new(17, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponStaff, SpeedFast),
            new(28, WeaponChannel.MeleeAction, ActPolearmSpin, WeaponStaff, SpeedFast),
        };
        private static readonly WeaponCue[] WeaponB2Thrust =
        {
            new(10, WeaponChannel.MeleeAction, ActThrust, WeaponStaff, SpeedFast),
            new(17, WeaponChannel.MeleeAction, ActThrust, WeaponStaff, SpeedFast),
            new(28, WeaponChannel.MeleeAction, ActThrust, WeaponStaff, SpeedFast),
        };

        private static readonly VoiceCue[] VoiceB2124 =
        {
            new(26, VocAttackMedium, IsHeavy: false),
            new(74, VocJumpUpMedium, IsHeavy: true),
        };
        private static readonly WeaponCue[] WeaponB2124 =
        {
            new(27, WeaponChannel.MeleeAction, ActSwipeVertical, WeaponStaff, SpeedFast),
            new(44, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponStaff, SpeedFast),
            new(62, WeaponChannel.MeleeAction, ActPolearmSpin, WeaponStaff, SpeedFast),
            new(74, WeaponChannel.MeleeSpecial, Sp2HLeapSpin, WeaponHalberd, SpeedFast),
            new(80, WeaponChannel.FireAndForget, FireKickFastHeavy, IsImpactClass: true),
        };

        // 4-stage Studio split (F167): Stage 3 Spin plays 1st sweep + overhead spin; Stage 4 Kicks owns 2nd sweep + vault + both kicks.
        private static readonly VoiceCue[] VoiceB2124Spin =
        {
            new(26, VocAttackMedium, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponB2124Spin =
        {
            new(27, WeaponChannel.MeleeAction, ActSwipeVertical, WeaponStaff, SpeedFast),
            new(44, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponStaff, SpeedFast),
        };

        private static readonly VoiceCue[] VoiceB2124Kicks =
        {
            new(27, VocJumpUpMedium, IsHeavy: true),
        };
        private static readonly WeaponCue[] WeaponB2124Kicks =
        {
            new(8, WeaponChannel.MeleeAction, ActPolearmSpin, WeaponStaff, SpeedFast),
            new(JadeStaffBeats.VaultFrame, WeaponChannel.MeleeSpecial, Sp2HLeapSpin, WeaponHalberd, SpeedFast),
            // The Studio dispatcher expands FireKickFastHeavy to both rightFoot and leftFoot start frames.
            new(30, WeaponChannel.FireAndForget, FireKickFastHeavy, IsImpactClass: true),
        };

        private static readonly VoiceCue[] VoiceChargeD2 =
        {
            new(5, VocAttackHeavy, IsHeavy: true),
        };
        private static readonly WeaponCue[] WeaponChargeD2 =
        {
            new(2, WeaponChannel.MeleeAction, ActChargeCompleteSwt, WeaponStaff, SpeedNormal, IsImpactClass: true),
            new(6, WeaponChannel.MeleeAction, ActChargedSwipe, WeaponStaff, SpeedFast),
        };

        private static readonly WeaponCue[] WeaponEarlyRelease =
        {
            new(6, WeaponChannel.MeleeAction, ActChargedSwipe, WeaponStaff, SpeedFast),
        };
        private static readonly WeaponCue[] WeaponRiposte =
        {
            new(6, WeaponChannel.MeleeAction, ActThrust, WeaponStaff, SpeedFast),
        };

        private static readonly VoiceCue[] VoiceShadowKick =
        {
            new(9, VocEffortMedium, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponShadowKick =
        {
            new(4, WeaponChannel.FireAndForget, FireForwardMotionSwt),
            new(10, WeaponChannel.FireAndForget, FireKickFastHeavy, IsImpactClass: true),
        };

        private static readonly VoiceCue[] VoiceRollTrip =
        {
            new(19, VocAttackLight, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponRollTrip =
        {
            new(9, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponStaff, SpeedFast),
            new(20, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponHalberd, SpeedFast),
        };

        private static readonly VoiceCue[] VoiceQuickstep =
        {
            new(9, VocEffortLight, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponQuickstep =
        {
            new(10, WeaponChannel.MeleeAction, ActThrust, WeaponStaff, SpeedFast),
        };

        private static readonly VoiceCue[] VoiceSpinningBo =
        {
            new(6, VocEffortHeavy, IsHeavy: true),
        };
        private static readonly WeaponCue[] WeaponSpinningBo =
        {
            new(6, WeaponChannel.MeleeSpecial, SpPolearmSpin, WeaponStaff, SpeedFast),
            new(25, WeaponChannel.MeleeSpecial, Sp2HMultiSpin, WeaponHalberd, SpeedFast),
            new(39, WeaponChannel.FireAndForget, FireFastSpinStutterWhoosh),
        };

        private static readonly WeaponCue[] WeaponRunFlower =
        {
            new(6, WeaponChannel.MeleeSpecial, SpPolearmSpin, WeaponStaff, SpeedFast),
            new(13, WeaponChannel.MeleeAction, ActPolearmSpin, WeaponStaff, SpeedFast),
            new(21, WeaponChannel.MeleeSpecial, Sp2HMultiSpin, WeaponHalberd, SpeedFast),
            new(28, WeaponChannel.FireAndForget, FireFastSpinStutterWhoosh),
            new(59, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponStaff, SpeedFast),
            new(88, WeaponChannel.MeleeAction, ActSwipeHorizontal, WeaponStaff, SpeedFast),
            // The Studio dispatcher expands this cue to both foot contacts.
            new(102, WeaponChannel.FireAndForget, FireKickFastHeavy, IsImpactClass: true),
        };

        private static readonly VoiceCue[] VoiceStaffSlam =
        {
            new(12, VocAttackHeavy, IsHeavy: true),
        };
        // Note: magicTremorWave (FW) intentionally omitted because f18 SeismicCrushCascade spawns
        // seismicCrushView.prefab which already plays native ground-crack shockwave audio.
        private static readonly WeaponCue[] WeaponStaffSlam =
        {
            new(6, WeaponChannel.MeleeAction, ActOverheadSpin, WeaponStaff, SpeedNormal),
            new(17, WeaponChannel.FireAndForget, FireWizardStaffImpactSlamDown, IsImpactClass: true),
        };

        private static readonly VoiceCue[] VoicePlungeSlam =
        {
            new(13, VocEffortHeavy, IsHeavy: true),
        };
        private static readonly WeaponCue[] WeaponPlungeSlam =
        {
            new(10, WeaponChannel.FireAndForget, FireForwardMotionSwt),
            new(17, WeaponChannel.FireAndForget, FirePlungeImpactSwt, IsImpactClass: true),
        };

        private static readonly VoiceCue[] VoiceRazorRang1 =
        {
            new(16, VocAttackMedium, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponRazorRang1 =
        {
            new(18, WeaponChannel.FireAndForget, FireThrowKnifeWhoosh),
        };

        private static readonly VoiceCue[] VoiceRazorRang2 =
        {
            new(27, VocEffortMedium, IsHeavy: false),
        };
        private static readonly WeaponCue[] WeaponRazorRang2 =
        {
            new(29, WeaponChannel.FireAndForget, FireThrowKnifeWhoosh),
        };

        // ---- Public Lifecycle API (called by JadeStaffMod / JadeStaffAnimator / JadeRazorRangVisual) ----

        internal static bool IsEnabled => _enabled;

        internal static void SetB2ThrustAudio(bool? enabled) => _b2ThrustAudio = enabled.HasValue ? (enabled.Value ? 1 : 0) : -1;

        internal static void SetEnabled(bool enabled)
        {
            _enabled = enabled;
            if (!enabled)
            {
                JadeImpactListener.Detach();
                JadeStaffAccent.Stop();
                StopAllWindUps(fadeMs: 25);
                StopAllProjectileSounds(fadeMs: 25);
            }
        }

        internal static void ResetForWorldChange()
        {
            JadeImpactListener.Detach();
            JadeStaffAccent.Stop();
            StopAllWindUps(fadeMs: 0);
            StopAllProjectileSounds(fadeMs: 0);
            HeroStates.Clear();
            SetB2ThrustAudio(null);
        }

        internal static void Shutdown()
        {
            JadeImpactListener.Detach();
            JadeStaffAccent.Stop();
            StopAllWindUps(fadeMs: 0);
            StopAllProjectileSounds(fadeMs: 0);
            HeroStates.Clear();
            SetB2ThrustAudio(null);
            _voiceArgs4 = null;
            _weaponArgs3 = null;
            _firstVoiceLogged = false;
            _firstVoiceEmptyLogged = false;
            _firstWeaponDlgLogged = false;
            _firstWeaponFireLogged = false;
            _firstProjectileOrbitLogged = false;
            _firstProjectileStraightLogged = false;
        }

        internal static void OnActionChanged(
            HeroView hero,
            HeroWeaponView? weaponView,
            long prevActionGuid,
            long newActionGuid,
            int newReqId)
        {
            if (hero == null || hero.Pointer == IntPtr.Zero) return;

            var state = GetOrCreateHeroState(hero.Pointer);
            bool cancelVoice = JadeChargeSound.CancelLightVoice(prevActionGuid, newActionGuid) &&
                state.LastVoiceWasFromB2 && state.LastVoiceRequestId == state.CurrentReqId;
            state.CurrentActionGuid = newActionGuid;
            state.CurrentReqId = newReqId;
            state.VoiceCountInAction = 0;
            state.DeferredB2VoicePending = state.DeferredB2SwipePending = false;

            StopWindUp(state.WindUp.Change(newActionGuid, newReqId, out bool play));
            if (!_enabled) return;

            // A brief hold can fall entirely between two graph evaluations.
            if (cancelVoice)
            {
                try
                {
                    if (state.LastVoiceHandle != null && state.LastVoiceHandle.IsValid)
                        state.LastVoiceHandle.Stop(hero, 30, AkCurveInterpolation.AkCurveInterpolation_Linear);
                }
                catch { }
                state.LastVoiceHandle = null;
                state.LastVoiceWasFromB2 = false;
                state.LastVoiceTime = -100f;
                state.LastVoiceWasHeavy = false;
            }

            if (play)
                TryTriggerWeaponCue(hero, weaponView, state,
                    new WeaponCue(0, WeaponChannel.FireAndForget, FireChargeWindUp, IsImpactClass: true),
                    Time.unscaledTime);
        }

        private static void StopWindUp(uint id, int fadeMs = 25)
        {
            if (id == 0) return;
            try { AkSoundEngine.StopPlayingID(id, fadeMs, AkCurveInterpolation.AkCurveInterpolation_Linear); }
            catch (Exception e) { JadeStaffMod.ReportError("wwise-charge-stop", e); }
        }

        private static void StopAllWindUps(int fadeMs)
        {
            foreach (var state in HeroStates.Values)
                StopWindUp(state.WindUp.Take(), fadeMs);
        }

        internal static void StopCharge(IntPtr heroPtr)
        {
            if (HeroStates.TryGetValue(heroPtr, out var state))
                StopWindUp(state.WindUp.Take());
        }

        internal static void ForgetHero(IntPtr heroPtr)
        {
            if (HeroStates.Remove(heroPtr, out var state))
                StopWindUp(state.WindUp.Take());
        }

        internal static void OnActionReleased(IntPtr heroPtr)
        {
            if (heroPtr == IntPtr.Zero) return;
            if (HeroStates.TryGetValue(heroPtr, out var state))
            {
                StopWindUp(state.WindUp.Take());
                state.DeferredB2VoicePending = state.DeferredB2SwipePending = false;
                state.CurrentActionGuid = 0;
                state.CurrentReqId = 0;
                state.VoiceCountInAction = 0;
            }
        }

        internal static void TriggerActionFrameEvents(
            HeroView hero,
            HeroWeaponView? weaponView,
            long actionGuid,
            int reqId,
            int prevFrame,
            int curFrame,
            bool holdingInput,
            JadeActionTimingSpec? studioTiming,
            JadeChargeContact chargeContact,
            in JadeStaffBeats beats,
            in JadeStaffReach reach,
            Transform[]? feet)
        {
            if (!_enabled || hero == null || hero.Pointer == IntPtr.Zero)
                return;

            // Parry is 100% handled by native ParryActionDataAsset.View — emit zero custom audio.
            if (actionGuid == JadeStaffPolicy.ActionParryGuid)
                return;

            if (curFrame <= prevFrame)
                return;

            bool Crossed(int frame) => frame >= 0 && prevFrame < frame && frame <= curFrame;
            int Cue(int source)
            {
                if (JadeChargeGrip.IsRelease(actionGuid)) return chargeContact.Cue(source);
                var frames = studioTiming?.Studio?.CueFrames;
                if (frames == null || frames.Length == 0) return source;
                return source >= 0 && source < frames.Length ? frames[source] : -1;
            }

            var state = GetOrCreateHeroState(hero.Pointer);
            if (state.CurrentActionGuid != actionGuid || state.CurrentReqId != reqId)
            {
                OnActionChanged(hero, weaponView, state.CurrentActionGuid, actionGuid, reqId);
            }

            float now = Time.unscaledTime;
            bool isStudioSplitB2124 = actionGuid == JadeStaffPolicy.ActionJadeB2124Guid && studioTiming?.Studio != null;

            // 1. Voice cues (max 1 per action, except unsplit 3-stage fallback B2124 allows 2).
            int maxVoices = (actionGuid == JadeStaffPolicy.ActionJadeB2124Guid && !isStudioSplitB2124) ? 2 : 1;
            if (state.VoiceCountInAction < maxVoices)
            {
                if (actionGuid == JadeStaffPolicy.ActionJadeB2Guid)
                {
                    if (JadeChargeSound.LightCueDue(Crossed(Cue(VoiceB2[0].Frame)), holdingInput,
                        curFrame, ref state.DeferredB2VoicePending))
                        TryTriggerVoiceCue(hero, state, VoiceB2[0], now, fromB2: true);
                }
                else
                {
                    ReadOnlySpan<VoiceCue> voices = GetVoiceCuesForAction(actionGuid, isStudioSplitB2124);
                    for (int i = 0; i < voices.Length && state.VoiceCountInAction < maxVoices; ++i)
                    {
                        var vc = voices[i];
                        if (Crossed(Cue(vc.Frame)))
                            TryTriggerVoiceCue(hero, state, vc, now, fromB2: false);
                    }
                }
            }

            // 2. Weapon / spatial cues.
            if (beats.Count > 0)
            {
                for (int i = 0; i < JadeStaffBeats.MotionSlots; ++i)
                {
                    if (beats.Motion(i, reach) is not { } beat) continue;
                    if (!beat.Crossed(prevFrame, curFrame) || !state.Played.TryPlay(actionGuid, reqId, i)) continue;
                    WeaponCue? cue = beat.Tone switch
                    {
                        JadeTone.Away => null,
                        JadeTone.Cartwheel => WeaponB2124Kicks[1],
                        JadeTone.Kick => WeaponB2124Kicks[2],
                        JadeTone.Spin => new WeaponCue(beat.Cue, WeaponChannel.MeleeAction, ActPolearmSpin),
                        JadeTone.Sweep or JadeTone.LowSweep => new WeaponCue(beat.Cue, WeaponChannel.MeleeAction, ActSwipeHorizontal),
                        _ => (_b2ThrustAudio != 0 ? WeaponB2Thrust : WeaponB2)[i]
                    };
                    ulong local = JadeStaffMod.BoundHeroRaw;
                    if (!JadeStaffAccent.Ready || local == 0 || hero.EntityRef.Raw != local)
                    {
                        if (cue.HasValue) TryTriggerWeaponCue(hero, weaponView, state, cue.Value, now, authoredBeat: true);
                        continue;
                    }
                    // A playing ID on the private tip doesn't prove audible output.
                    // Keep one game-owned weapon cue per swing, even on a miss.
                    bool native = beat.NativeOnWeapon && cue.HasValue &&
                        TryTriggerWeaponCue(hero, weaponView, state, cue.Value, now, authoredBeat: true);
                    JadeOrigin origin = default;
                    SoundHost? source = weaponView != null
                        ? JadeStaffWeaponVisual.MotionHost(weaponView.Pointer, beat, i, feet, out origin) : null;
                    bool fallback = source == null;
                    if (fallback)
                        source = beat.Tone == JadeTone.Kick ? ResolveHeroSoundHost(hero) : ResolveWeaponSoundHost(weaponView, hero);
                    bool kick = beat.Tone == JadeTone.Kick;
                    if (kick && cue.HasValue)
                        native = TryTriggerWeaponCue(hero, weaponView, state, cue.Value, now, authoredBeat: true, source: source);
                    bool submitted = !kick && JadeStaffAccent.Play(beat.Tone, reqId, source);
                    if (state.MotionLogs < 22)
                    {
                        ++state.MotionLogs;
                        string placement = fallback ? "fallback" : origin.ToString();
                        string layer = !submitted ? "none" : JadeStaffAccent.HasRecording(beat.Tone) ? "recorded" : "synth";
                        string route = native ? (kick ? "foot" : "weapon") : cue.HasValue ? "failed" : "none";
                        JadeStaffMod.Write($"Studio motion req={reqId} slot={i} tone={beat.Tone} frame={beat.Cue} " +
                            $"source={placement} layer={layer} native={route}");
                    }
                }
                return;
            }
            ReadOnlySpan<WeaponCue> weapons = GetWeaponCuesForAction(actionGuid, isStudioSplitB2124);
            for (int i = 0; i < weapons.Length; ++i)
            {
                var wc = weapons[i];
                if (actionGuid == JadeStaffPolicy.ActionJadeB2Guid && i == 0)
                {
                    if (JadeChargeSound.LightCueDue(Crossed(Cue(wc.Frame)), holdingInput,
                        curFrame, ref state.DeferredB2SwipePending))
                        TryTriggerWeaponCue(hero, weaponView, state, wc, now);
                }
                else if (studioTiming != null && wc.EventId == FireKickFastHeavy)
                {
                    foreach (var hit in studioTiming.HitWindows)
                        if (hit.Part != JadeHitPart.Staff && Crossed(hit.StartFrame))
                            TryTriggerWeaponCue(hero, weaponView, state, wc, now);
                }
                else if (Crossed(Cue(wc.Frame)))
                    TryTriggerWeaponCue(hero, weaponView, state, wc, now);
            }
        }

        // ---- Independent Razor-Rang Projectile SoundHost API ----

        internal static uint StartProjectileOrbitSound(ProjectileView view)
        {
            if (!_enabled || view == null || view.Pointer == IntPtr.Zero)
                return 0u;

            try
            {
                SoundHost? host = ResolveProjectileSoundHost(view);
                if (host == null) return 0u;

                EnforceProjectileConcurrencyLimit();
                uint playingId = FireCombatEventOnHost(FireFastSpinStutterWhoosh, host);
                if (playingId != 0u)
                {
                    ActiveProjectileSounds.Add(new ActiveProjectileSound(view.Pointer, playingId));
                    if (!_firstProjectileOrbitLogged)
                    {
                        _firstProjectileOrbitLogged = true;
                        JadeStaffMod.Write("native Wwise projectile orbit audio active: event=" + FireFastSpinStutterWhoosh + " playingId=" + playingId);
                    }
                }
                return playingId;
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("wwise-proj-orbit", e);
                return 0u;
            }
        }

        internal static uint TriggerProjectileStraightSound(ProjectileView view, uint previousOrbitPlayingId)
        {
            if (view == null || view.Pointer == IntPtr.Zero)
                return 0u;

            if (previousOrbitPlayingId != 0u)
                StopProjectileSound(view.Pointer, previousOrbitPlayingId, fadeMs: 35);

            if (!_enabled) return 0u;

            try
            {
                SoundHost? host = ResolveProjectileSoundHost(view);
                if (host == null) return 0u;

                EnforceProjectileConcurrencyLimit();
                uint playingId = FireCombatEventOnHost(FireThrowAxeWhoosh, host);
                if (playingId != 0u)
                {
                    ActiveProjectileSounds.Add(new ActiveProjectileSound(view.Pointer, playingId));
                    if (!_firstProjectileStraightLogged)
                    {
                        _firstProjectileStraightLogged = true;
                        JadeStaffMod.Write("native Wwise projectile straight audio active: event=" + FireThrowAxeWhoosh +
                            " playingId=" + playingId + " stoppedOrbit=" + previousOrbitPlayingId);
                    }
                }
                return playingId;
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("wwise-proj-straight", e);
                return 0u;
            }
        }

        internal static void StopProjectileSound(IntPtr viewPtr, uint playingId, int fadeMs = 30)
        {
            if (playingId == 0u) return;

            for (int i = ActiveProjectileSounds.Count - 1; i >= 0; --i)
            {
                var entry = ActiveProjectileSounds[i];
                if (entry.PlayingId == playingId || (viewPtr != IntPtr.Zero && entry.ViewPtr == viewPtr && entry.PlayingId == playingId))
                    ActiveProjectileSounds.RemoveAt(i);
            }

            try
            {
                AkSoundEngine.StopPlayingID(playingId, fadeMs, AkCurveInterpolation.AkCurveInterpolation_Linear);
            }
            catch { }
        }

        private static void EnforceProjectileConcurrencyLimit()
        {
            while (ActiveProjectileSounds.Count >= MaxConcurrentProjectileSounds)
            {
                var oldest = ActiveProjectileSounds[0];
                ActiveProjectileSounds.RemoveAt(0);
                try
                {
                    if (oldest.PlayingId != 0u)
                        AkSoundEngine.StopPlayingID(oldest.PlayingId, 25, AkCurveInterpolation.AkCurveInterpolation_Linear);
                }
                catch { }
            }
        }

        private static void StopAllProjectileSounds(int fadeMs)
        {
            for (int i = 0; i < ActiveProjectileSounds.Count; ++i)
            {
                uint pid = ActiveProjectileSounds[i].PlayingId;
                if (pid == 0u) continue;
                try
                {
                    AkSoundEngine.StopPlayingID(pid, fadeMs, AkCurveInterpolation.AkCurveInterpolation_Linear);
                }
                catch { }
            }
            ActiveProjectileSounds.Clear();
        }

        // ---- Native Wwise Voice & Weapon Dispatch ----

        private static void TryTriggerVoiceCue(
            HeroView hero,
            HeroAudioState state,
            VoiceCue cue,
            float now,
            bool fromB2)
        {
            // Enforce hard real-time anti-spam cooldowns; never defer when blocked.
            float requiredGap = state.LastVoiceWasHeavy ? HeavyVoiceMinInterval : VoiceMinInterval;
            if (now - state.LastVoiceTime < requiredGap)
                return;
            if (state.LastVoiceId == cue.VocalizationId && now - state.LastSameVoiceTime < SameVoiceCooldown)
                return;

            try
            {
                if (!WwiseGlobalDefinitions.IsInitialized) return;
                var defs = WwiseGlobalDefinitions.Instance;
                DialogueEventReference? voiceEvent = defs?.Voices?.TimelineVoiceEvent;
                if (voiceEvent == null) return;

                SoundHost? host = ResolveHeroSoundHost(hero);
                if (host == null) return;
                ISoundHost? ihost = AsISoundHost(host);
                if (ihost == null) return;

                uint genderSwitch = hero.GenderType == HeroGender.Female
                    ? VoiceGenderFeminine
                    : VoiceGenderMasculine;

                uint voiceCharacterId = VoiceCharacterHeroFallback;
                try
                {
                    SwitchReference? customVoice = hero.CustomVoiceSwitch;
                    if (customVoice != null && customVoice.IsSet)
                    {
                        uint cid = customVoice.GetId(hero);
                        if (cid != 0u) voiceCharacterId = cid;
                    }
                }
                catch { }

                uint helmetFutzId = ResolveHelmetAccessorySwitchId(hero);

                var args = _voiceArgs4 ??= new Il2CppStructArray<uint>(4);
                args[0] = genderSwitch;
                args[1] = cue.VocalizationId;
                args[2] = voiceCharacterId;
                args[3] = helmetFutzId;

                var handle = voiceEvent.Post(
                    ihost,
                    args,
                    hero,
                    0,
                    AkCurveInterpolation.AkCurveInterpolation_Linear,
                    false);

                bool isValid = handle != null && handle.IsValid;
                uint postId = handle != null ? handle.PostId : 0u;
                var status = handle != null ? handle.Status : WwiseEventSystem.EventStatus.None;
                if (!isValid && postId == 0u)
                {
                    if (!_firstVoiceEmptyLogged)
                    {
                        _firstVoiceEmptyLogged = true;
                        JadeStaffMod.Write("WARN native Wwise Cerim voice returned empty handle: gender=" +
                            (genderSwitch == VoiceGenderFeminine ? "Female" : "Male") +
                            " voc=" + cue.VocalizationId + " char=" + voiceCharacterId +
                            " helmetFutz=" + helmetFutzId + " status=" + status);
                    }
                    return;
                }

                state.VoiceCountInAction++;
                state.LastVoiceTime = now;
                state.LastVoiceWasHeavy = cue.IsHeavy;
                state.LastVoiceId = cue.VocalizationId;
                state.LastSameVoiceTime = now;
                state.LastVoiceHandle = fromB2 ? handle : null;
                state.LastVoiceWasFromB2 = fromB2;
                state.LastVoiceRequestId = state.CurrentReqId;

                if (!_firstVoiceLogged)
                {
                    _firstVoiceLogged = true;
                    JadeStaffMod.Write("native Wwise Cerim voice active: gender=" +
                        (genderSwitch == VoiceGenderFeminine ? "Female" : "Male") +
                        " voc=" + cue.VocalizationId +
                        " char=" + voiceCharacterId +
                        " helmetFutz=" + (helmetFutzId != 0u) +
                        " postId=" + postId +
                        " isValid=" + isValid +
                        " status=" + status);
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("wwise-voice", e);
            }
        }

        private static bool TryTriggerWeaponCue(
            HeroView hero,
            HeroWeaponView? weaponView,
            HeroAudioState state,
            WeaponCue cue,
            float now,
            bool authoredBeat = false,
            SoundHost? source = null)
        {
            // BeatPlayback already de-duplicates by action/request/sub-ID. A wall-clock
            // cooldown here loses individual jabs or kicks at speed or after dropped frames.
            if (!authoredBeat && cue.IsImpactClass)
            {
                if (cue.EventId != FireChargeWindUp && state.LastImpactTimes.TryGetValue(cue.EventId, out float lastT) &&
                    now - lastT < SameImpactDedup)
                    return false;
            }
            else if (!authoredBeat)
            {
                if (now - state.LastWhooshTime < WeaponWhooshMinInterval)
                    return false;
            }

            try
            {
                SoundHost? host = source ?? ResolveWeaponSoundHost(weaponView, hero);
                if (host == null) return false;

                bool posted = false;
                uint postId = 0u;
                bool isValid = false;
                var status = WwiseEventSystem.EventStatus.None;

                if (cue.Channel == WeaponChannel.FireAndForget)
                {
                    postId = FireCombatEventOnHost(cue.EventId, host);
                    posted = postId != 0u;
                    isValid = posted;
                }
                else
                {
                    if (!WwiseGlobalDefinitions.IsInitialized) return false;
                    var weaponsDef = WwiseGlobalDefinitions.Instance?.Weapons;
                    DialogueEventReference? dlg = cue.Channel == WeaponChannel.MeleeSpecial
                        ? weaponsDef?.MeleeSpecialsEvent
                        : weaponsDef?.MeleeActionEvent;
                    if (dlg == null) return false;

                    ISoundHost? ihost = AsISoundHost(host);
                    if (ihost == null) return false;

                    // Exact Combat.pck HIRC 3-arg order: [WeaponType, ActionEventId, AttackSpeed]
                    var args = _weaponArgs3 ??= new Il2CppStructArray<uint>(3);
                    args[0] = cue.WeaponTypeId;
                    args[1] = cue.EventId;
                    args[2] = cue.SpeedId;

                    Il2CppSystem.Object context = (Il2CppSystem.Object?)weaponView ?? hero;
                    var handle = dlg.Post(
                        ihost,
                        args,
                        context,
                        0,
                        AkCurveInterpolation.AkCurveInterpolation_Linear,
                        false);
                    isValid = handle != null && handle.IsValid;
                    postId = handle != null ? handle.PostId : 0u;
                    status = handle != null ? handle.Status : WwiseEventSystem.EventStatus.None;
                    posted = isValid || postId != 0u;
                }

                if (posted)
                {
                    if (cue.EventId == FireChargeWindUp)
                        state.WindUp.PlayingId = postId;
                    else if (cue.IsImpactClass)
                        state.LastImpactTimes[cue.EventId] = now;
                    else
                        state.LastWhooshTime = now;

                    if (cue.Channel == WeaponChannel.FireAndForget)
                    {
                        if (!_firstWeaponFireLogged)
                        {
                            _firstWeaponFireLogged = true;
                            JadeStaffMod.Write("native Wwise weapon FireAndForget active: event=" + cue.EventId +
                                " playingId=" + postId);
                        }
                    }
                    else if (!_firstWeaponDlgLogged)
                    {
                        _firstWeaponDlgLogged = true;
                        JadeStaffMod.Write("native Wwise weapon audio active: channel=" + cue.Channel +
                            " event=" + cue.EventId + " weaponType=" + cue.WeaponTypeId +
                            " postId=" + postId + " isValid=" + isValid + " status=" + status);
                    }
                }
                return posted;
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("wwise-weapon", e);
                return false;
            }
        }

        private static uint FireCombatEventOnHost(uint eventId, SoundHost host)
        {
            if (eventId == 0u || host == null || !host.IsActive) return 0u;

            try
            {
                var eventSys = Wwise.Current?.Events;
                if (eventSys != null)
                {
                    ISoundHost? ihost = AsISoundHost(host);
                    if (ihost != null)
                    {
                        uint pid = eventSys.FireAndForget(eventId, ihost);
                        if (pid != 0u) return pid;
                    }
                }
            }
            catch { }

            // Direct AkSoundEngine fallback (same pattern proven in StealthInvisibility.cs).
            try
            {
                ulong goId = host.Id != 0 ? host.Id : host.GameObject;
                if (goId != 0)
                    return AkSoundEngine.PostEvent(eventId, goId);
            }
            catch { }

            return 0u;
        }

        // ---- Host & Helmet Switch Resolution ----

        private static uint ResolveHelmetAccessorySwitchId(HeroView hero)
        {
            try
            {
                SwitchReference? over = hero.HelmetAccessorySwitchOverride;
                if (over != null && over.IsSet)
                {
                    uint id = over.GetId(hero);
                    if (id != 0u) return id;
                }

                SwitchReference? helmetSwitch = hero.HelmetFoleySoundSource?.AccessorySwitch;
                if (helmetSwitch != null && helmetSwitch.IsSet)
                {
                    uint id = helmetSwitch.GetId(hero);
                    if (id != 0u) return id;
                }
            }
            catch { }
            return 0u;
        }

        private static SoundHost? ResolveHeroSoundHost(HeroView hero)
        {
            if (hero == null) return null;
            try
            {
                SoundHost? host = hero.PrimarySoundHost;
                if (host != null && host.IsActive)
                    return host;
                if (hero.gameObject != null)
                {
                    host = hero.gameObject.GetComponentInChildren(Il2CppType.Of<SoundHost>(), false)?.TryCast<SoundHost>();
                    if (host != null && host.IsActive)
                        return host;
                }
            }
            catch { }
            return null;
        }

        private static SoundHost? ResolveWeaponSoundHost(HeroWeaponView? weaponView, HeroView hero)
        {
            if (weaponView != null)
            {
                try
                {
                    SoundHost? wh = weaponView.AudioCompanion?.WeaponSoundHost;
                    if (wh != null && wh.IsActive)
                        return wh;
                }
                catch { }
            }
            return ResolveHeroSoundHost(hero);
        }

        private static SoundHost? ResolveProjectileSoundHost(ProjectileView view)
        {
            if (view == null) return null;
            try
            {
                SoundHost? host = view.PrimarySoundHost;
                if (host != null && host.IsActive)
                    return host;
                if (view.gameObject != null)
                {
                    host = view.gameObject.GetComponentInChildren(Il2CppType.Of<SoundHost>(), false)?.TryCast<SoundHost>();
                    if (host != null && host.IsActive)
                        return host;
                }
                host = view.m_owningCompanion?.WeaponSoundHost;
                if (host != null && host.IsActive)
                    return host;
            }
            catch { }
            return null;
        }

        private static ISoundHost? AsISoundHost(SoundHost? host)
        {
            if (host == null || host.Pointer == IntPtr.Zero) return null;
            return host.TryCast<ISoundHost>() ?? new ISoundHost(host.Pointer);
        }

        private static HeroAudioState GetOrCreateHeroState(IntPtr heroPtr)
        {
            if (!HeroStates.TryGetValue(heroPtr, out var state))
            {
                state = new HeroAudioState();
                HeroStates[heroPtr] = state;
            }
            return state;
        }

        private static ReadOnlySpan<VoiceCue> GetVoiceCuesForAction(long actionGuid, bool isStudioSplitB2124) => actionGuid switch
        {
            JadeStaffPolicy.ActionJadeB1Guid => VoiceB1,
            JadeStaffPolicy.ActionJadeB2Guid => VoiceB2,
            JadeStaffPolicy.ActionJadeB2124Guid => isStudioSplitB2124 ? VoiceB2124Spin : VoiceB2124,
            JadeStaffPolicy.ActionJadeB2124KicksGuid => VoiceB2124Kicks,
            JadeStaffPolicy.ActionChargeD2Guid or JadeStaffPolicy.ActionChargeEarlyGuid => VoiceChargeD2,
            JadeStaffPolicy.ActionRunShadowKickGuid => VoiceShadowKick,
            JadeStaffPolicy.ActionRunFlowerGuid => VoiceSpinningBo,
            JadeStaffPolicy.ActionRollTripGuid => VoiceRollTrip,
            JadeStaffPolicy.ActionQuickstepStrikeGuid => VoiceQuickstep,
            JadeStaffPolicy.ActionRuneSpinningBoGuid => VoiceSpinningBo,
            JadeStaffPolicy.ActionRuneStaffSlamGuid => VoiceStaffSlam,
            JadeStaffPolicy.ActionPlungeSlamGuid => VoicePlungeSlam,
            JadeStaffPolicy.ActionRazorRang1Guid => VoiceRazorRang1,
            JadeStaffPolicy.ActionRazorRang2Guid => VoiceRazorRang2,
            _ => ReadOnlySpan<VoiceCue>.Empty,
        };

        private static ReadOnlySpan<WeaponCue> GetWeaponCuesForAction(long actionGuid, bool isStudioSplitB2124) => actionGuid switch
        {
            JadeStaffPolicy.ActionJadeB1Guid => WeaponB1,
            JadeStaffPolicy.ActionJadeB2Guid => _b2ThrustAudio == 1 ? WeaponB2Thrust : WeaponB2,
            JadeStaffPolicy.ActionJadeB2124Guid => isStudioSplitB2124 ? WeaponB2124Spin : WeaponB2124,
            JadeStaffPolicy.ActionJadeB2124KicksGuid => WeaponB2124Kicks,
            JadeStaffPolicy.ActionChargeD2Guid => WeaponChargeD2,
            JadeStaffPolicy.ActionChargeEarlyGuid => WeaponEarlyRelease,
            JadeStaffPolicy.ActionRiposteGuid => WeaponRiposte,
            JadeStaffPolicy.ActionRunShadowKickGuid => WeaponShadowKick,
            JadeStaffPolicy.ActionRunFlowerGuid => WeaponRunFlower,
            JadeStaffPolicy.ActionRollTripGuid => WeaponRollTrip,
            JadeStaffPolicy.ActionQuickstepStrikeGuid => WeaponQuickstep,
            JadeStaffPolicy.ActionRuneSpinningBoGuid => WeaponSpinningBo,
            JadeStaffPolicy.ActionRuneStaffSlamGuid => WeaponStaffSlam,
            JadeStaffPolicy.ActionPlungeSlamGuid => WeaponPlungeSlam,
            JadeStaffPolicy.ActionRazorRang1Guid => WeaponRazorRang1,
            JadeStaffPolicy.ActionRazorRang2Guid => WeaponRazorRang2,
            _ => ReadOnlySpan<WeaponCue>.Empty,
        };
    }
}
