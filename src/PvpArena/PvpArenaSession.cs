using System;
using System.Collections.Concurrent;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        private static readonly SimFailurePolicy DuelTick = new(), FfaTick = new(), ArenaTick = new();
        private static readonly ConcurrentDictionary<string, SimFailurePolicy> HookErrors = new();
        private static readonly ConcurrentDictionary<string, long> EventTimes = new();
        private static bool AllowEvent(string site)
        {
            long now = Environment.TickCount64;
            if (EventTimes.TryGetValue(site, out long last)) return now - last >= 10000 && EventTimes.TryUpdate(site, now, last);
            return EventTimes.TryAdd(site, now);
        }
        private static int _verifiedFrames;
        private static long _epoch;
        private static bool _session;
        private static MoonQuantumGame _game;
        private static volatile FrameOwner _owner = new(0, 0);
        private enum Slot { Duel, Ffa, Engage, Arena, Armor, Restock, Master, Match }
        private static readonly IntentSlot<Action<Frame>>[] Intents = Array.ConvertAll(Enum.GetValues<Slot>(), _ => new IntentSlot<Action<Frame>>());

        private static void Submit(Slot slot, string name, Action<Frame> action)
        {
            var owner = _owner;
            if (owner.Hero == 0) { Write($"rejected {name} no bound hero epoch={owner.Epoch}"); return; }
            Intents[(int)slot].Submit(owner, name, action);
        }
        private static EntityRef GetLocalHeroRef() => new() { Raw = _owner.Hero };
        private static void Consume(Slot slot, Frame f, bool permitted)
        {
            var request = Intents[(int)slot].Take();
            if (request == null) return;
            var owner = _owner;
            if (!permitted || !owner.Accepts(request.Owner))
            {
                Write($"rejected {request.Name} issuer={request.Owner.Epoch}/{request.Owner.Hero} current={owner.Epoch}/{owner.Hero} frame={_verifiedFrames}");
                return;
            }
            request.Value(f);
            Write($"consumed {request.Name} epoch={owner.Epoch} hero={owner.Hero} frame={_verifiedFrames}");
        }
        private static void Invalidate()
        {
            if (_owner.Hero != 0 || _owner.Epoch != _epoch) _owner = new(_epoch, 0);
            for (int i = 0; i < Intents.Length; i++) Consume((Slot)i, null, false);
        }

        private static bool Writable(Frame f) => _session && f != null && f.IsVerified && f.Game is { } game && game == _game && game.IsOffline;

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || __result == null) return;
                _session = false;
                ++_epoch;
                Invalidate();
                RestoreShared();
                _game = null;
                _verifiedFrames = 0;
                HookErrors.Clear(); EventTimes.Clear();
                DuelTick.Reset(); FfaTick.Reset(); ArenaTick.Reset();
                ResetDuelStateOnReload(); ResetFfaStateOnShutdown(); ResetArenaStateOnReload();
                _session = true;
                Write($"new Quantum simulation session epoch={_epoch}; PvP/FFA/Arena session state reset");
            }
            catch (Exception ex) { HookFailed(nameof(AfterCreateSystems), ex); }
        }

        private static void BeforeGameDestroy(MoonQuantumGame __instance)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || __instance != _game) return;
                try
                {
                    // Reacquire the game's verified frame before native OnDestroy saves it. Never retain a Frame pointer.
                    var f = __instance.Session?.FrameVerified?.TryCast<Frame>();
                    if (Writable(f)) ReleaseFrameState(f);
                }
                catch (Exception ex) { HookFailed(nameof(ReleaseFrameState), ex); }
                _session = false;
                Invalidate();
                RestoreShared();
                ResetDuelStateOnReload(); ResetFfaStateOnShutdown(); ResetArenaStateOnReload();
                _game = null;
                Write($"session ended epoch={_epoch}; shared overrides released");
            }
            catch (Exception ex) { HookFailed(nameof(BeforeGameDestroy), ex); }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || !_session || SiteDisabled(nameof(AfterEndOfFrame))) return;
                if (__0 == null || !__0.IsVerified || __0.Game is not { } game || !game.IsOffline || (_game != null && _game != game))
                {
                    Invalidate(); SiteSuccess(nameof(AfterEndOfFrame)); return;
                }
                _game = game;
                ++_verifiedFrames;
                ulong hero = ReadHero(__0);
                if (_owner.Hero != hero) _owner = new(_epoch, hero);
                RunTick("duel", DuelTick, TickDuelModule, __0, Slot.Duel, Slot.Duel);
                RunTick("ffa", FfaTick, TickFfaModule, __0, Slot.Ffa, Slot.Engage);
                RunTick("arena", ArenaTick, TickArenaModule, __0, Slot.Arena, Slot.Match);
                SiteSuccess(nameof(AfterEndOfFrame));
            }
            catch (Exception ex) { Invalidate(); HookFailed(nameof(AfterEndOfFrame), ex); }
        }

        private static ulong ReadHero(Frame f)
        {
            try
            {
                if (SiteDisabled(nameof(ReadHero))) return 0;
                var hero = f.GetPlayerHero(0);
                SiteSuccess(nameof(ReadHero));
                return hero.IsValid ? hero.Raw : 0;
            }
            catch (Exception ex) { HookFailed(nameof(ReadHero), ex); return 0; }
        }

        private static void RunTick(string module, SimFailurePolicy policy, Action<Frame> tick, Frame f, Slot first, Slot last)
        {
            try
            {
                for (var slot = first; slot <= last; slot++) Consume(slot, f, !policy.Disabled);
                if (policy.Disabled) return;
                tick(f); policy.Success();
            }
            catch (Exception ex) { ReportFailure(module, ex, policy); }
        }
        private static bool SiteDisabled(string site) => HookErrors.TryGetValue(site, out var state) && state.Disabled;
        private static void SiteSuccess(string site) { if (HookErrors.TryGetValue(site, out var state)) state.Success(); }
        private static void HookFailed(string hook, Exception ex) => ReportFailure(hook, ex, null);
        private static void ReportFailure(string site, Exception ex, SimFailurePolicy tick)
        {
            try
            {
                var policy = tick ?? HookErrors.GetOrAdd(site, static _ => new SimFailurePolicy());
                var decision = policy.Failure(Environment.TickCount64);
                if (!decision.Log) return;
                string suppressed = $"; suppressed {decision.Suppressed}";
                if (policy.Disabled) Write($"DISABLED {site} after {SimFailurePolicy.Threshold} failures: {ex.GetType().Name}{suppressed}");
                else Write($"{site} ERROR frame={_verifiedFrames}{suppressed}: " + (decision.Full ? ex.ToString() : ex.GetType().Name + ": " + ex.Message));
            }
            catch { /* Diagnostics must not throw back into Quantum. */ }
        }
    }
}
