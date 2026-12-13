using System;
using System.Collections.Generic;
using System.Threading;
using System.Runtime.CompilerServices;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppQuantum;
using static CrucibleUnlock.FourthKeepersPolicy;
using EntityView = Il2CppMoon.Forsaken.EntityView;

namespace CrucibleUnlock
{
    internal static partial class FourthKeepersRuntime
    {
        // Only this integer crosses threads. A new game can reuse native
        // addresses and entity IDs, while its simulation frame starts over.
        private static int _viewSession;
        private static void BeginViewSession() => Interlocked.Increment(ref _viewSession);
        internal static int ViewSession => Volatile.Read(ref _viewSession);

        internal static unsafe bool TryReadKeeperSample(Frame frame, EntityRef entity, bool greatSword, out KeeperSample sample)
        {
            sample = new KeeperSample { Frame = frame.Number };
            var action = (ActionComponent*)ComponentPointer(frame, entity, Volatile.Read(ref _actionIndex));
            if (action == null) return false;
            sample.Action = action->ActionLayerData.Id.Value;
            sample.Request = ActionRequest(action);
            // ActionData.GetCurrentTimelineTime reads StateTimeCursor for
            // humanoids. A paired dummy instead runs on its own director.
            sample.Time = action->ActionCtx.StateTimeCursor.RawValue;
            if (sample.Action == KeepersBlinkGuid)
            {
                if (sample.Time >= TeleportStart && frame.TryGet<TransformComponent>(entity, out var current))
                {
                    var ai = (AiControllerComponent*)FindKeeperController(frame, entity);
                    if (ai != null)
                    {
                        var goal = ai->OverrideDestination;
                        sample.AtDestination = InArena(goal) &&
                            System.Math.Abs(current.Position.X.RawValue - goal.X.RawValue) <= SimulationSecondRaw / 2 &&
                            System.Math.Abs(current.Position.Z.RawValue - goal.Z.RawValue) <= SimulationSecondRaw / 2;
                    }
                }
            }
            else if (TryReadKeeperPair(frame, entity, sample.Action, !greatSword, out var director, out var pair))
            {
                ref var state = ref pair->InstanceData;
                sample.Director = director.Raw;
                sample.Action = pair->Data.Id.Value;
                sample.Time = state.Time.RawValue;
                sample.Missed = state.FailedLockVictim;
                sample.Held = state.VictimLocked && !sample.Missed;
                if (sample.Held && Exists(frame, state.Victim) && frame.IsPlayerControlled(state.Victim))
                    sample.Victim = state.Victim.Raw;
            }
            return true;
        }

        internal static unsafe UnityEngine.Vector3 EffectPoint(Frame frame, EntityRef entity, bool leaving,
            HumanoidEnemyView view)
        {
            if (leaving)
            {
                var action = (ActionComponent*)ComponentPointer(frame, entity, Volatile.Read(ref _actionIndex));
                if (action != null && InArena(action->ActionCtx.StartPosition))
                    return FPMathUtils.ToUnityVector3(action->ActionCtx.StartPosition);
            }
            if (frame.TryGet<TransformComponent>(entity, out var current) && InArena(current.Position))
                return FPMathUtils.ToUnityVector3(current.Position);
            return view.transform.position;
        }
    }

    // Main-thread state is owned by a single (frame context, actor, view)
    // binding. No Unity or audio handles cross into the simulation.
    internal static class FourthKeepersPresentation
    {
        private sealed class Playback
        {
            internal IntPtr Context;
            internal ulong Actor;
            internal bool GreatSword, ShieldClipReady;
            internal int NextClipCheck, Session;
            internal FourthKeeperCues Cues;
            internal readonly FourthKeeperEffects Effects = new();
            internal readonly FourthKeeperBlade Blade = new();
            private readonly HashSet<(uint Event, string Result)> _reported = new();

            internal void Report(uint id, string result)
            {
                if (_reported.Add((id, result)))
                    TrialRepairLog.Write($"[fourth-keepers] CUE {(GreatSword ? "GS" : "SS")} event={id} result={result}");
            }
        }

        private static readonly Dictionary<IntPtr, Playback> Owners = new();
        private static int _errors;
        internal static bool HasOwners => Owners.Count != 0;

        internal static void StopWithoutNativeReads()
        {
            Owners.Clear();
            _errors = 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Tick(HumanoidEnemyView view, Frame frame, EntityRef actor, bool greatSword, bool standby)
        {
            try
            {
                var key = view.Pointer;
                if (!view.IsBoundToEntity || view.EntityRef.Raw != actor.Raw || !FourthKeepersRuntime.IsCouncilMemberAlive(frame, actor))
                {
                    Release(key);
                    return;
                }
                var context = frame.Context.Pointer;
                int session = FourthKeepersRuntime.ViewSession;
                if (!Owners.TryGetValue(key, out var state) || state.Actor != actor.Raw || state.Context != context ||
                    state.GreatSword != greatSword || state.Session != session)
                {
                    Release(key);
                    state = new Playback { Context = context, Actor = actor.Raw, GreatSword = greatSword, Session = session };
                    Owners.Add(key, state);
                }
                if (!greatSword)
                {
                    try { state.Blade.Bind(view); }
                    catch (Exception e) { Error(e); }
                }
                if (standby)
                {
                    state.Effects.DashTrail(view, false);
                    if (!greatSword && !state.ShieldClipReady && frame.Number >= state.NextClipCheck)
                    {
                        state.NextClipCheck = frame.Number + 60;
                        try { state.ShieldClipReady = EnemyRestorationReactionViews.TryPrimeShieldBlink(); }
                        catch (Exception e) { Error(e); }
                    }
                    state.Effects.Warm(view, frame.Number, !greatSword);
                    return;
                }
                if (!FourthKeepersRuntime.TryReadKeeperSample(frame, actor, greatSword, out var sample))
                {
                    // A transient missing component is not a new execution.
                    state.Effects.DashTrail(view, false);
                    return;
                }
                if (!state.Cues.Advance(sample, greatSword, out var cue)) return;
                try { state.Effects.DashTrail(view, cue.Trail); }
                catch (Exception e) { Error(e); }
                if (!greatSword && sample.Action == SwordShieldGrabGuid && sample.Director != 0)
                {
                    try { state.Effects.Warm(view, frame.Number, shield: true); }
                    catch (Exception e) { Error(e); }
                }
                if (cue.Depart || cue.Arrive)
                {
                    bool spawned = false;
                    try
                    {
                        state.Effects.Warm(view, frame.Number, !greatSword);
                        var point = FourthKeepersRuntime.EffectPoint(frame, actor, cue.Depart, view);
                        spawned = state.Effects.Portal(cue.Depart, point, view.transform.rotation);
                    }
                    catch (Exception e) { Error(e); }
                    // The source and target each include a SoundHost startup event.
                    // Only post it directly when the corresponding particles couldn't spawn.
                    uint portal = cue.Depart ? 2907302081u : 1182563162u;
                    if (spawned) state.Report(portal, "portal-prefab");
                    else Post(state, portal, view.PrimarySoundHost);
                }
                if (cue.Body != 0) Post(state, cue.Body, view.PrimarySoundHost);
                if (cue.Victim != 0 && sample.Victim != 0 &&
                    EntityViewTracker.TryGetByEntityRef(frame, new EntityRef { Raw = sample.Victim }, out EntityView victim) &&
                    victim != null && victim.IsBoundToEntity && victim.EntityRef.Raw == sample.Victim)
                {
                    Post(state, cue.Victim, victim.PrimarySoundHost);
                    if (!greatSword && sample.Director != 0 &&
                        EntityViewTracker.TryGetByEntityRef(frame, new EntityRef { Raw = sample.Director }, out EntityView pair))
                        state.Effects.RelayImpact(pair?.TryCast<PairedActionView>(), view, victim, sample.Director);
                }
                if (cue.Shield != 0) PostWeapon(state, view, cue.Shield, true);
                if (cue.Blade != 0) PostWeapon(state, view, cue.Blade, false);
            }
            catch (Exception e) { Error(e); }
        }

        private static void PostWeapon(Playback state, HumanoidEnemyView view, uint id, bool shield)
        {
            SoundHost host = null;
            try
            {
                var companion = shield ? view.OffHandItemView?.TryCast<EnemyShieldView>()?.AudioCompanion :
                    view.MainWeaponView?.AudioCompanion;
                if (FourthKeeperBlade.BelongsTo(companion, view)) host = companion.WeaponSoundHost;
            }
            catch (Exception e) { Error(e); }
            Post(state, id, host, view.PrimarySoundHost);
        }

        private static void Post(Playback state, uint id, SoundHost host, SoundHost fallback = null)
        {
            try
            {
                if (host == null || !host.IsActive || (host.Id == 0 && host.GameObject == 0)) host = fallback;
                ulong owner = host == null || !host.IsActive ? 0 : host.Id != 0 ? host.Id : host.GameObject;
                if (owner == 0) state.Report(id, "no-host");
                else state.Report(id, Emit(id, owner) == 0 ? "rejected" : "posted");
            }
            catch (Exception e) { Error(e); }
        }

        // Keep resolution of the optional Wwise bridge inside the audio guard.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint Emit(uint id, ulong owner) => AkSoundEngine.PostEvent(id, owner);

        internal static void Release(IntPtr key)
        {
            if (!Owners.Remove(key, out var state)) return;
            try { state.Blade.Release(); }
            catch (Exception e) { Error(e); }
            try { state.Effects.DashTrail(null, false); }
            catch (Exception e) { Error(e); }
            try { state.Effects.Release(); }
            catch (Exception e) { Error(e); }
        }

        internal static void Error(Exception e)
        {
            if (++_errors <= 4) TrialRepairLog.Write("[fourth-keepers] view cue skipped " + e.Message);
        }
    }
}
