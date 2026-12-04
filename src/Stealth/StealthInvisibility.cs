using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Stealth
{
    // Module A: InvisibilitySystem registration, Layer-1 movement unlock via persistent invisibility handoff,
    // HeroView InvisibilityVisualEffect attachment & renderer sync, empty-timeline guard, and spectre rune acquisition.
    public sealed partial class StealthMod
    {
        private sealed class PersistentInvisibilityState
        {
            public long ActionGuid;
            public long FocusDrainPerSecondRaw;
            public long MinimumDurationRaw;
            public bool BreakOnDamage;
            public bool BreakOnAttack;
            public long TimeInvisibleRaw;
            public bool HandoffActive;
        }

        private static SystemBase _invisibilitySystem;
        private static int _invisibilityEnableChecks;
        private static bool _shelfTopUpDone;
        private static int _invisExecLogs, _invisBreakLogs, _invisDieLogs, _visualAttachLogs, _timelineGuardLogs;
        private static int _invisHandoffLogs, _invisDeactivateLogs, _invisVisualSyncLogs, _invisVisualEventLogs;

        private static readonly Dictionary<ulong, PersistentInvisibilityState> PersistentInvis = new();
        private static readonly List<ulong> PersistentKeysScratch = new();
        private static volatile bool _localHeroPersistentInvisible;
        private static ulong _visualCheckedHeroRaw;
        private static bool _visualFallbackActive;
        private static int _lastVisualChildCount = -1;
        private static int _visualSyncFrameCounter;
        private static int _visualMismatchFrames;
        private static int _focusCompIdx = -1;
        private static int _heroCompIdx = -1;
        private static int _transform3DCompIdx = -1;

        private static void ResetInvisibilitySession()
        {
            _invisibilitySystem = null;
            _invisibilityEnableChecks = 0;
            _shelfTopUpDone = false;
            _invisExecLogs = 0;
            _invisBreakLogs = 0;
            _invisDieLogs = _visualAttachLogs = _timelineGuardLogs = 0;
            _invisHandoffLogs = 0;
            _invisDeactivateLogs = 0;
            _invisVisualSyncLogs = 0;
            _invisVisualEventLogs = 0;
            PersistentInvis.Clear();
            PersistentKeysScratch.Clear();
            _localHeroPersistentInvisible = false;
            _visualCheckedHeroRaw = 0;
            _visualFallbackActive = false;
            _lastVisualChildCount = -1;
            _visualSyncFrameCounter = 0;
            _visualMismatchFrames = 0;
        }

        // ---- 1. SystemSetup.CreateSystems: register missing InvisibilitySystem ------------------

        private static void RegisterMissingInvisibilitySystem(ref Il2CppReferenceArray<SystemBase> systems)
        {
            try
            {
                var present = new HashSet<string>();
                foreach (var sys in systems) CollectSystemTree(sys, present, 0);
                string[] missing = StealthPolicy.MissingSystems(present);
                Write("systems: InvisibilitySystem=" + present.Contains(StealthPolicy.InvisibilitySystemName) +
                      "; total=" + present.Count);
                if (missing.Length == 0) return;

                var grown = new Il2CppReferenceArray<SystemBase>(systems.Length + missing.Length);
                for (int i = 0; i < systems.Length; ++i) grown[i] = systems[i];
                for (int i = 0; i < missing.Length; ++i)
                {
                    SystemBase created = new InvisibilitySystem();
                    grown[systems.Length + i] = created;
                    _invisibilitySystem = created;
                }
                systems = grown;
                Write("APPENDED missing systems: " + string.Join(", ", missing));
            }
            catch (Exception e) { Error("register-invisibility-system", e); }
        }

        private static void CollectSystemTree(SystemBase system, HashSet<string> present, int depth)
        {
            if (system == null || depth > 16) return;
            string name = system.GetIl2CppType().Name;
            present.Add(name);
            if (name == StealthPolicy.InvisibilitySystemName && _invisibilitySystem == null)
                _invisibilitySystem = system;
            var children = system._children;
            if (children != null)
                foreach (var child in children) CollectSystemTree(child, present, depth + 1);
        }

        private static void EnsureInvisibilitySystemEnabled(Frame f)
        {
            if (_invisibilityEnableChecks >= 3 || _invisibilitySystem == null) return;
            bool on = _invisibilitySystem.IsEnabledInHierarchy(f);
            if (!on)
            {
                _invisibilitySystem.Enable(f);
                Write("ENABLED InvisibilitySystem (was off); now=" + _invisibilitySystem.IsEnabledInHierarchy(f));
            }
            else if (_invisibilityEnableChecks == 0)
            {
                Write("InvisibilitySystem enabled");
            }
            ++_invisibilityEnableChecks;
        }

        // ---- 2. Persistent invisibility handoff (frees Action Layer 1 movement) & diagnostics ------

        private static bool BeforeActionDataCanExecute(ActionData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_enabled || !_invisibilityEnabled || PersistentInvis.Count == 0 || __instance == null || !__1.IsValid)
                return true;
            try
            {
                if (PersistentInvis.TryGetValue(__1.Raw, out var state) && __instance.Guid.Value == state.ActionGuid)
                {
                    __result = StealthPolicy.CanToggleOffPersistent(state.TimeInvisibleRaw, state.MinimumDurationRaw);
                    return false;
                }
            }
            catch (Exception e) { Error("invis-can-execute", e); }
            return true;
        }

        private static bool BeforeInvisibilityActionExecute(InvisibilityActionData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_enabled || !_invisibilityEnabled || __instance == null || __0 == null || !__1.IsValid)
                return true;
            try
            {
                if (!PersistentInvis.TryGetValue(__1.Raw, out var state))
                    return true;

                if (StealthPolicy.CanToggleOffPersistent(state.TimeInvisibleRaw, state.MinimumDurationRaw))
                    DeactivatePersistentInvisibility(__0, __1, __instance, "toggle-off");
                __result = false;
                return false;
            }
            catch (Exception e) { Error("invis-pre-execute", e); }
            return true;
        }

        private static void AfterInvisibilityActionExecute(InvisibilityActionData __instance, Frame __0, EntityRef __1, bool __result)
        {
            try
            {
                if (!Active("execute") || !_enabled || __0 == null || _invisExecLogs >= 20) return;
                if (__0.IsVerified) { Write("invisibility Execute action=" + (__instance?.Guid.Value ?? 0) + " entity=" + __1.Raw + " ok=" + __result); ++_invisExecLogs; }
                Success("execute");
            }
            catch (Exception e) { Error("execute", e); }
        }

        private static void AfterInvisibilityActionUpdate(InvisibilityActionData __instance, Frame __0, EntityRef __1, FP __2)
        {
            try
            {
                if (!_enabled || !_invisibilityEnabled || __instance == null || __0 == null || !__0.IsVerified || !__1.IsValid)
                    return;
                bool nowInvisible = __instance.IsCurrentlyInvisible(__0, __1);
                if (!StealthPolicy.ShouldBeginPersistentInvisibility(nowInvisible, PersistentInvis.ContainsKey(__1.Raw)))
                    return;

                var state = new PersistentInvisibilityState
                {
                    ActionGuid = __instance.Guid.Value,
                    FocusDrainPerSecondRaw = __instance.FocusDrainPerSecond.RawValue,
                    MinimumDurationRaw = __instance.MinimumDuration.RawValue,
                    BreakOnDamage = __instance.BreakOnDamage,
                    BreakOnAttack = __instance.BreakOnAttack,
                    TimeInvisibleRaw = 0,
                    HandoffActive = true,
                };
                PersistentInvis[__1.Raw] = state;
                SyncLocalHeroPersistentFlag(__1.Raw, true);

                if (Interlocked.Increment(ref _invisHandoffLogs) <= 30)
                {
                    double drainPerSec = state.FocusDrainPerSecondRaw / 65536.0;
                    double minDur = state.MinimumDurationRaw / 65536.0;
                    Write("invisibility handoff entity=" + __1.Raw + " action=" + state.ActionGuid +
                          " drain=" + drainPerSec.ToString("0.##", CultureInfo.InvariantCulture) + "/s" +
                          " minDur=" + minDur.ToString("0.##", CultureInfo.InvariantCulture) + "s" +
                          " breakDmg=" + state.BreakOnDamage + " breakAtk=" + state.BreakOnAttack);
                }
            }
            catch (Exception e) { Error("invis-handoff-update", e); }
        }

        private static void AfterInvisibilityHasFinished(InvisibilityActionData __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_enabled || !_invisibilityEnabled || __result || !__1.IsValid) return;
            try
            {
                if (StealthPolicy.ShouldFinishLayerForPersistent(PersistentInvis.ContainsKey(__1.Raw)))
                    __result = true;
            }
            catch (Exception e) { Error("invis-has-finished", e); }
        }

        private static bool BeforeInvisibilityPerformCleanup(InvisibilityActionData __instance, Frame __0, EntityRef __1, bool __2)
        {
            if (!_enabled || !_invisibilityEnabled || !__1.IsValid) return true;
            try
            {
                if (PersistentInvis.TryGetValue(__1.Raw, out var state) &&
                    StealthPolicy.ShouldSkipCleanupForHandoff(true, state.HandoffActive))
                {
                    state.HandoffActive = false;
                    return false;
                }
            }
            catch (Exception e) { Error("invis-perform-cleanup", e); }
            return true;
        }

        private static unsafe void UpdatePersistentInvisibility(Frame f)
        {
            if (PersistentInvis.Count == 0 || f == null) return;
            PersistentKeysScratch.Clear();
            foreach (ulong k in PersistentInvis.Keys) PersistentKeysScratch.Add(k);

            long dtRaw = f.DeltaTime.RawValue;
            for (int i = 0; i < PersistentKeysScratch.Count; ++i)
            {
                ulong raw = PersistentKeysScratch[i];
                if (!PersistentInvis.TryGetValue(raw, out var state)) continue;
                var entity = new EntityRef { Raw = raw };

                try
                {
                    if (!entity.IsValid || !AiTargetableComponent.IsInvisible(f, entity))
                    {
                        PersistentInvis.Remove(raw);
                        SyncLocalHeroPersistentFlag(raw, false);
                        if (entity.IsValid) EmitInvisibilityDeactivated(f, entity, state.ActionGuid);
                        if (Interlocked.Increment(ref _invisDeactivateLogs) <= 30)
                            Write("invisibility ended externally entity=" + raw);
                        continue;
                    }

                    if (dtRaw > 0) state.TimeInvisibleRaw += dtRaw;

                    var heroComp = TryGetCompPtr<HeroComponent>(f, entity, ref _heroCompIdx, "HeroComponent");
                    if (heroComp != null && StealthPolicy.ShouldBreakOnAttack(
                            state.BreakOnAttack, (int)heroComp->Flags, state.TimeInvisibleRaw, state.MinimumDurationRaw))
                    {
                        DeactivatePersistentInvisibility(f, entity, null, "attack");
                        continue;
                    }

                    var focus = TryGetCompPtr<FocusComponent>(f, entity, ref _focusCompIdx, "FocusComponent");
                    if (focus != null && dtRaw > 0)
                    {
                        long drainRaw = StealthPolicy.ComputeFocusDrainRaw(state.FocusDrainPerSecondRaw, dtRaw);
                        bool infinite = focus->InfiniteEnabled;
                        long currentRaw = focus->Amount.RawValue;
                        if (!StealthPolicy.HasEnoughFocusForDrain(currentRaw, drainRaw, infinite))
                        {
                            DeactivatePersistentInvisibility(f, entity, null, "focus-depleted");
                            continue;
                        }
                        if (!infinite && drainRaw > 0)
                        {
                            focus->Drain(f, PayloadProxyAPI.GetEmpty(), entity, new FP { RawValue = drainRaw });
                            if (focus->Amount.RawValue <= 0)
                                DeactivatePersistentInvisibility(f, entity, null, "focus-depleted");
                        }
                    }
                }
                catch (Exception e) { Error("invis-persistent-tick", e); }
            }

            ulong localRaw = Volatile.Read(ref _binding).Hero;
            _localHeroPersistentInvisible = localRaw != 0 && PersistentInvis.ContainsKey(localRaw);
        }

        private static unsafe void EmitInvisibilityDeactivated(Frame f, EntityRef entity, long actionGuid)
        {
            if (f == null || !entity.IsValid) return;
            FPVector3 pos = default;
            var tr = TryGetCompPtr<Transform3D>(f, entity, ref _transform3DCompIdx, "Transform3D");
            if (tr != null) pos = tr->Position;
            f.Events.InvisibilityDeactivated(entity, new AssetGuid { Value = actionGuid }, pos);
        }

        private static void DeactivatePersistentInvisibility(Frame f, EntityRef entity, InvisibilityActionData action, string reason)
        {
            if (!PersistentInvis.TryGetValue(entity.Raw, out var state)) return;
            PersistentInvis.Remove(entity.Raw);
            SyncLocalHeroPersistentFlag(entity.Raw, false);

            try
            {
                if (f != null && entity.IsValid)
                {
                    action ??= Asset<InvisibilityActionData>(f, state.ActionGuid);
                    if (action != null) action.SetInvisible(f, entity, false);
                    EmitInvisibilityDeactivated(f, entity, state.ActionGuid);
                }
                if (Interlocked.Increment(ref _invisDeactivateLogs) <= 30)
                {
                    double seconds = state.TimeInvisibleRaw / 65536.0;
                    Write("invisibility deactivated entity=" + entity.Raw + " reason=" + reason +
                          " duration=" + seconds.ToString("0.00", CultureInfo.InvariantCulture) + "s");
                }
            }
            catch (Exception e) { Error("invis-deactivate-" + reason, e); }
        }

        private static void SyncLocalHeroPersistentFlag(ulong entityRaw, bool active)
        {
            ulong localRaw = Volatile.Read(ref _binding).Hero;
            if (localRaw != 0 && entityRaw == localRaw)
                _localHeroPersistentInvisible = active;
        }

        private static void AfterInvisibilityDamageResolved(Frame __0, Damage __1, DamageResponse __2)
        {
            if (!_enabled || __0 == null) return;
            bool needBreak = _invisibilityEnabled && PersistentInvis.Count > 0;
            bool wantDiag = Active("damage") && _invisBreakLogs < 5;
            if (!wantDiag && !needBreak) return;
            try
            {
                if (!__0.IsVerified) return;
                if (wantDiag) { Write("InvisibilitySystem.OnDamageResolved hit entity=" + __1.HitEntity.Raw); ++_invisBreakLogs; }
                if (Active("damage")) Success("damage");
                if (needBreak && PersistentInvis.TryGetValue(__1.HitEntity.Raw, out var state) &&
                    StealthPolicy.ShouldBreakOnDamage(
                        state.BreakOnDamage,
                        (int)__2.Type,
                        __2.AmountTaken.RawValue,
                        __2.PoiseDamageTaken.RawValue,
                        __2.StaggerTaken.RawValue))
                {
                    DeactivatePersistentInvisibility(__0, __1.HitEntity, null, "damage");
                }
            }
            catch (Exception e) { Error("damage", e); }
        }

        private static void AfterInvisibilityPlayerDied(Frame __0, EntityRef __1, Damage __2, DamageResponse __3, int __4)
        {
            if (!_enabled || __0 == null) return;
            bool needBreak = _invisibilityEnabled && PersistentInvis.Count > 0;
            bool wantDiag = Active("died") && _invisDieLogs < 5;
            if (!wantDiag && !needBreak) return;
            try
            {
                if (!__0.IsVerified) return;
                if (wantDiag) { Write("InvisibilitySystem.OnPlayerDied entity=" + __1.Raw); ++_invisDieLogs; }
                if (Active("died")) Success("died");
                if (needBreak && PersistentInvis.ContainsKey(__1.Raw))
                    DeactivatePersistentInvisibility(__0, __1, null, "died");
            }
            catch (Exception e) { Error("died", e); }
        }

        // ---- 3. HeroView dynamic InvisibilityVisualEffect, full renderer sync & timeline guard ---

        private static void AfterHeroViewOnEnable(HeroView __instance)
        {
            try { if (Active("visual-enable")) { EnsureInvisibilityVisualEffect(__instance, "OnEnable"); Success("visual-enable"); } }
            catch (Exception e) { Error("visual-enable", e); }
        }

        private static void AfterHeroViewBoundToEntity(HeroView __instance, Frame __0, EntityRef __1)
        {
            try { if (Active("visual-bound")) { EnsureInvisibilityVisualEffect(__instance, "OnBoundToEntity"); Success("visual-bound"); } }
            catch (Exception e) { Error("visual-bound", e); }
        }

        private static void EnsureHeroVisualEffectFromTracker()
        {
            ulong heroRaw = Volatile.Read(ref _binding).Hero;
            if (heroRaw == 0) return;

            bool wantInvisible = _localHeroPersistentInvisible;
            bool needBind = _visualCheckedHeroRaw != heroRaw;
            int tick = ++_visualSyncFrameCounter;
            if (!needBind && !wantInvisible && !_visualFallbackActive && _visualMismatchFrames == 0 && (tick % 120) != 0)
                return;

            try
            {
                if (!EntityViewTracker.TryGetByEntityRef(new EntityRef { Raw = heroRaw }, out Il2CppMoon.Forsaken.EntityView ev) ||
                    ev == null || ev.gameObject == null)
                    return;

                var effect = EnsureInvisibilityVisualEffect(ev, "EntityViewTracker");
                if (effect == null) return;

                if (needBind)
                {
                    _visualCheckedHeroRaw = heroRaw;
                    if (Interlocked.Increment(ref _visualAttachLogs) <= 20)
                        Write("invis visual ready (tracker) hero=" + heroRaw + " go=" + ev.gameObject.name +
                              " renderers=" + (effect.m_renderers?.Count ?? -1));
                }

                if (!StealthPolicy.ShouldApplyVisualFallback(wantInvisible, effect.m_isInvisible))
                {
                    _visualMismatchFrames = 0;
                    if (!wantInvisible)
                    {
                        _visualFallbackActive = false;
                    }
                    else if (effect.m_isInvisible && (tick % 30) == 0)
                    {
                        var all = ev.gameObject.GetComponentsInChildren(Il2CppType.Of<UnityEngine.Renderer>(), false);
                        int childCount = all?.Length ?? 0;
                        if (childCount != _lastVisualChildCount)
                        {
                            RefreshAndSupplementRenderers(effect, out int totalChild);
                            _lastVisualChildCount = totalChild;
                            effect.ApplyAlphaToRenderers(effect.m_currentAlpha);
                        }
                    }
                }
                else
                {
                    int mismatchFrames = ++_visualMismatchFrames;
                    if (StealthPolicy.ShouldTriggerVisualFallback(wantInvisible, effect.m_isInvisible, mismatchFrames))
                    {
                        _visualMismatchFrames = 0;
                        if (wantInvisible)
                        {
                            RefreshAndSupplementRenderers(effect, out int totalChild);
                            effect.SetInvisible(true, StealthPolicy.DefaultInvisibilityAlpha, StealthPolicy.DefaultFadeInDuration);
                            _visualFallbackActive = true;
                            _lastVisualChildCount = totalChild;
                            if (Interlocked.Increment(ref _invisVisualSyncLogs) <= 30)
                                Write("invis visual synced ON go=" + ev.gameObject.name +
                                      " renderers=" + (effect.m_renderers?.Count ?? -1) + " totalChild=" + totalChild);
                        }
                        else
                        {
                            effect.SetInvisible(false, 1.0f, StealthPolicy.DefaultFadeOutDuration);
                            _visualFallbackActive = false;
                            if (Interlocked.Increment(ref _invisVisualSyncLogs) <= 30)
                                Write("invis visual synced OFF go=" + ev.gameObject.name +
                                      " renderers=" + (effect.m_renderers?.Count ?? -1));
                        }
                    }
                }
            }
            catch (Exception e) { Error("invis-visual-tracker", e); }
        }

        private static InvisibilityVisualEffect EnsureInvisibilityVisualEffect(Il2CppMoon.Forsaken.EntityView entityView, string stage)
        {
            if (!_enabled || entityView == null) return null;
            try
            {
                var go = entityView.gameObject;
                if (go == null) return null;
                var effectType = Il2CppType.Of<InvisibilityVisualEffect>();
                var effect = go.GetComponent(effectType)?.TryCast<InvisibilityVisualEffect>();
                bool added = false;
                if (effect == null)
                {
                    effect = go.AddComponent(effectType)?.TryCast<InvisibilityVisualEffect>();
                    added = effect != null;
                }
                if (effect == null) return null;

                if (effect.m_entityView == null) effect.m_entityView = entityView;
                if (added)
                {
                    // AddComponent runs Awake/OnEnable while m_entityView is still null; cycle enabled
                    // once m_entityView is bound so OnEnable sees the EntityView and subscribes cleanly.
                    try
                    {
                        effect.enabled = false;
                        effect.enabled = true;
                    }
                    catch (Exception) { }
                }
                int totalChild = -1;
                if (added || effect.m_renderers == null || effect.m_renderers.Count == 0)
                    RefreshAndSupplementRenderers(effect, out totalChild);
                if (added && Interlocked.Increment(ref _visualAttachLogs) <= 20)
                    Write("attached InvisibilityVisualEffect on HeroView (" + stage + ") go=" + go.name +
                          " renderers=" + (effect.m_renderers?.Count ?? -1) + " totalChild=" + totalChild);
                return effect;
            }
            catch (Exception e) { Error("invis-visual-" + stage, e); return null; }
        }

        private static void RefreshAndSupplementRenderers(InvisibilityVisualEffect effect, out int totalChild)
        {
            totalChild = 0;
            if (effect == null) return;
            try { effect.RefreshRenderers(); }
            catch (Exception) { }

            var go = effect.gameObject;
            if (go == null) return;
            var all = go.GetComponentsInChildren(Il2CppType.Of<UnityEngine.Renderer>(), false);
            if (all == null) return;
            totalChild = all.Length;

            var list = effect.m_renderers;
            if (list == null) return;

            var seen = new HashSet<IntPtr>();
            for (int i = 0; i < list.Count; ++i)
            {
                var existing = list[i];
                if (existing != null) seen.Add(existing.Pointer);
            }

            for (int i = 0; i < all.Length; ++i)
            {
                var r = all[i]?.TryCast<UnityEngine.Renderer>();
                if (r == null || !seen.Add(r.Pointer)) continue;
                string typeName = r.GetIl2CppType()?.Name ?? "";
                if (StealthPolicy.IsExcludedVisualRendererType(typeName)) continue;
                try
                {
                    if (ShaderApi.HasProperty(r, ShaderPropertyIdFloat.DitheredAlpha))
                        list.Add(r);
                }
                catch (Exception) { }
            }
        }

        private static void BeforeInvisibilityActivated(InvisibilityVisualEffect __instance, EventInvisibilityActivated __0)
        {
            try
            {
                if (!Active("invis-activated-prep") || !_enabled || __instance == null) return;
                if (__instance.m_entityView == null)
                    __instance.m_entityView = __instance.gameObject?.GetComponent(Il2CppType.Of<Il2CppMoon.Forsaken.EntityView>())?.TryCast<Il2CppMoon.Forsaken.EntityView>();
                RefreshAndSupplementRenderers(__instance, out int totalChild);
                _lastVisualChildCount = totalChild;
                _visualMismatchFrames = 0;
                Success("invis-activated-prep");
                if (Interlocked.Increment(ref _invisVisualEventLogs) <= 20)
                    Write("invis visual OnInvisibilityActivated go=" + (__instance.gameObject?.name ?? "null") +
                          " entity=" + (__0?.Entity.Raw ?? 0) +
                          " renderers=" + (__instance.m_renderers?.Count ?? -1) + " totalChild=" + totalChild);
            }
            catch (Exception e) { Error("invis-activated-prep", e); }
        }

        private static void AfterInvisibilityDeactivated(InvisibilityVisualEffect __instance, EventInvisibilityDeactivated __0)
        {
            if (!_enabled || __instance == null) return;
            _visualMismatchFrames = 0;
            _visualFallbackActive = false;
            if (Interlocked.Increment(ref _invisVisualEventLogs) <= 20)
                Write("invis visual OnInvisibilityDeactivated go=" + (__instance.gameObject?.name ?? "null") +
                      " entity=" + (__0?.Entity.Raw ?? 0) +
                      " renderers=" + (__instance.m_renderers?.Count ?? -1));
        }

        // Shipped InvisibilityActionView (spectreView.prefab) has empty Timeline and 0 serialized bindings.
        // Skip TimelineActionView playback cleanly so no NullReferenceException fires while InvisibilityVisualEffect
        // drives the alpha fade and shader state.
        private static bool BeforeTimelineStartView(TimelineActionView __instance)
        {
            try
            {
                if (!Active("timeline-start-guard") || !_enabled || __instance == null) return true;
                bool isInvis = __instance.TryCast<InvisibilityActionView>() != null;
                if (!isInvis) return true;
                bool hasTimeline = __instance.Timeline != null || __instance.m_runningTimeline != null;
                bool hasEffective = __instance.EffectiveTimeline != null;
                Success("timeline-start-guard");
                if (StealthPolicy.ShouldGuardEmptyTimeline(isInvis, hasTimeline, hasEffective))
                {
                    if (Interlocked.Increment(ref _timelineGuardLogs) <= 10)
                        Write("guarded empty Timeline on InvisibilityActionView.OnStartView");
                    return false;
                }
            }
            catch (Exception e) { Error("timeline-start-guard", e); }
            return true;
        }

        private static bool BeforeTimelineUpdateView(TimelineActionView __instance, float __0)
        {
            try
            {
                if (!Active("timeline-update-guard") || !_enabled || __instance == null) return true;
                bool isInvis = __instance.TryCast<InvisibilityActionView>() != null;
                if (!isInvis) return true;
                bool hasRunning = __instance.m_runningTimeline != null || __instance.Timeline != null;
                bool hasEffective = __instance.EffectiveTimeline != null;
                Success("timeline-update-guard");
                if (StealthPolicy.ShouldGuardEmptyTimeline(isInvis, hasRunning, hasEffective))
                    return false;
            }
            catch (Exception e) { Error("timeline-update-guard", e); }
            return true;
        }

        // ---- 4. Spectre utility rune (3603178977604993781) acquisition --------------------------

        private static bool InitSpectreAndShop(Frame f)
        {
            var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
            if (spectre == null || f.InstanceDataStorage?.m_storageItemAttachments?.m_lookup?.ContainsKey(StealthPolicy.SpectreRuneGuid) != true) return false;
            long firstAction = spectre.Actions != null && spectre.Actions.Length > 0 ? spectre.Actions[0].Id.Value : 0;
            RuneDataRef runeRef = RunesAPI.GetRune(f, new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } });
            if (runeRef.IsDefault || !spectre.IsUtility || firstAction != StealthPolicy.SpectreActionGuid) return false;
            if (!spectre.CanBeDropped)
            {
                RestoreAssets.Add(() => { if (spectre.CanBeDropped) spectre.CanBeDropped = false; });
                spectre.CanBeDropped = true;
            }
            Write("spectre verified: guid=" + spectre.Guid.Value + " isUtility=" + spectre.IsUtility +
                  " canBeDropped=" + spectre.CanBeDropped + " action=" + firstAction +
                  " runeIndex=" + runeRef.m_index + " default=" + runeRef.IsDefault);

            return true;
        }

        private static void StockEleanorSpectre(Frame f)
        {
            var always = UnconditionalStockConditions(f);

            foreach (var (level, guid) in StealthPolicy.EleanorStockTables)
            {
                try
                {
                    var table = Asset<VendorTableData>(f, guid);
                    if (table == null) { Write("eleanor L" + level + " table missing: " + guid); continue; }
                    var kept = new List<VendorTableData.VendorTableItem>();
                    int removed = 0;
                    var old = table.Items;
                    if (old != null)
                    {
                        for (int k = 0; k < old.Length; ++k)
                        {
                            var row = old[k];
                            if (row?.Item != null && row.Item.ItemData.Id.Value == StealthPolicy.SpectreRuneGuid) ++removed;
                            else kept.Add(row);
                        }
                    }

                    if (removed != 0) continue; // Native/another mod owns an existing row.
                    const int extra = 1;
                    var items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(kept.Count + extra);
                    for (int k = 0; k < kept.Count; ++k) items[k] = kept[k];
                    {
                        items[kept.Count] = new VendorTableData.VendorTableItem
                        {
                            Item = new PersistentItemInstance
                            {
                                ItemData = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } },
                                Level = 1,
                                Stack = new PersistentStackData { Count = 1 },
                                Durability = new PersistentDurabilityData { Durability = 100 },
                            },
                            Conditions = always,
                        };
                    }
                    var owned = items[kept.Count];
                    RestoreShopRows.Add(() =>
                    {
                        var current = table.Items;
                        if (current == null) return;
                        var rest = new List<VendorTableData.VendorTableItem>();
                        foreach (var row in current) if (row?.Pointer != owned.Pointer) rest.Add(row);
                        if (rest.Count == current.Length) return;
                        bool original = rest.Count == (old?.Length ?? 0);
                        for (int i = 0; original && i < rest.Count; ++i) original = rest[i]?.Pointer == old[i]?.Pointer;
                        table.Items = original ? old : new Il2CppReferenceArray<VendorTableData.VendorTableItem>(rest.ToArray());
                    });
                    table.Items = items;
                    var back = table.Items;
                    if (back == null || back.Length != kept.Count + extra)
                        throw new InvalidOperationException("Items readback mismatch");
                    Write("eleanor L" + level + " table=" + guid + " shipped=" + kept.Count + " spectre=" + extra);
                }
                catch (Exception e) { Error("eleanor-L" + level, e); }
            }
        }

        private static ConditionCollection UnconditionalStockConditions(Frame f)
        {
            var rows = Asset<VendorTableData>(f, StealthPolicy.IlariaLevel1StockTable)?.Items;
            if (rows == null || rows.Length == 0 || rows[0] == null)
                throw new InvalidOperationException("Ilaria L1 template row missing");
            var c = rows[0].Conditions;
            static int N<T>(Il2CppReferenceArray<T> a) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase => a?.Length ?? 0;
            int used = N(c.WorldEvents) + N(c.Quests) + N(c.QuestSteps) + N(c.Activities) + N(c.Boons) + N(c.HasItems) + N(c.HasModifiers) + N(c.TimesOfDay);
            if (used != 0 || c.HasGold.Gold != 0)
                throw new InvalidOperationException("Ilaria L1 template row is conditional (" + used + ")");
            return c;
        }

        private static void TopUpEleanorSpectreShelves(Frame f)
        {
            _shelfTopUpDone = true;
            var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
            if (spectre == null) return;
            var storage = f.InstanceDataStorage;
            var lookup = storage?.m_storageRuntimeActivity?.m_lookup;
            if (lookup == null) { Write("eleanor shelves SKIP: RuntimeActivity storage missing"); return; }

            var spectreRef = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } };
            foreach (var (level, guid) in StealthPolicy.EleanorRestockActivities)
            {
                try
                {
                    if (!lookup.ContainsKey(guid)) continue;
                    var activity = storage.Resolve(new RuntimeActivityId { InternalId = guid }).Get(f);
                    var shelf = activity == null ? default : activity.GetInventoryEntity(f);
                    if (!shelf.IsValid || InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) continue;
                    if (InventoryAPI.GetItemMatchingCount(f, shelf, spectreRef, false) > 0)
                    {
                        Write("eleanor L" + level + " shelf=" + shelf.Raw + " already stocks spectre");
                        continue;
                    }
                    var item = ItemsAPI.Create(f, spectre, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                    if (item.IsValid)
                        InventoryAPI.TransferCount(f, shelf, item, 1, NewInventoryItemSource.Loot, true, false, false);
                    int after = InventoryAPI.GetItemMatchingCount(f, shelf, spectreRef, false);
                    Write("eleanor L" + level + " shelf=" + shelf.Raw + " added spectre count=" + after);
                }
                catch (Exception e) { Error("eleanor-shelf-L" + level, e); }
            }
        }

        private static bool GiveSpectre(Frame f, EntityRef hero)
        {
            var spectre = Asset<HeroRuneData>(f, StealthPolicy.SpectreRuneGuid);
            if (spectre == null) return false;
            var id = new AssetRefHeroItemData { Id = new AssetGuid { Value = StealthPolicy.SpectreRuneGuid } };
            int before = InventoryAPI.GetItemMatchingCount(f, hero, id, true);
            bool added = false;
            if (before == 0)
            {
                var item = ItemsAPI.Create(f, spectre, 1, ItemRarity.White, NewInventoryItemSource.Loot);
                added = item.IsValid && InventoryAPI.DirectlyAddItemToInventoryOrDropAsBag(f, hero, item, NewInventoryItemSource.Loot, false);
            }
            int after = before > 0 ? before : InventoryAPI.GetItemMatchingCount(f, hero, id, true);
            bool confirmed = StealthPolicy.GrantConfirmed(before, added, after);
            Write("spectre grant epoch=" + _binding.Epoch + " hero=" + hero.Raw + " added=" + added + " count=" + before + "->" + after + " confirmed=" + confirmed);
            return confirmed;
        }
    }
}
