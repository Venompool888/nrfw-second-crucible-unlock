#nullable enable
using System;

namespace NRFWJadeStaff
{
    internal enum JadeImpact { None, Heavy, Crack, Strong, Guard, Boot, Finish }
    internal readonly record struct JadeImpactCue(long Action, int Request, JadeImpact Sound, int Variant);

    internal readonly record struct JadeDamageRegistration(nint Listener, nint Method)
    {
        internal const int EventId = 235, Confirmed = 4;

        // Build 22928553 reports IntPtr, but invoker 2309 forwards slot 3
        // unchanged. Require this exact pairing regardless of the image base.
        internal static bool Supports(uint token, int type, long register, long invoker) =>
            token == 0x060080a8 && type == 0x18 && register > 0x5fee080 && invoker > 0x563260 &&
            register - 0x5fee080 == invoker - 0x563260;

        internal void Pack(Span<nint> args, nint handleSlot, nint idSlot, nint stageSlot)
        {
            args[0] = handleSlot;
            args[1] = idSlot;
            args[2] = Listener;
            args[3] = Method;
            args[4] = stageSlot;
        }

        internal bool Matches(nint listener, nint method, int id, int stage) =>
            Listener != 0 && Method != 0 && Listener == listener && Method == method &&
            id == EventId && stage == Confirmed;
    }

    // Bridge the two clocks with value copies only. Frame.AddEvent stamps the simulation
    // frame number (not GameFrameNumber). The view may consume several ticks together.
    internal sealed class JadeResolvedHits
    {
        private readonly record struct Entry(ulong Hero, int Tick, int Damage, int Request, long Action, int Cycle);
        private readonly Entry[] _ticks = new Entry[64];
        private readonly JadeBeatPlayback _heard = new();
        private readonly int[] _next = new int[3];
        private Entry _last;

        internal void Clear()
        {
            lock (_ticks)
            {
                _last = default;
                Array.Clear(_ticks);
                Array.Clear(_next);
                _heard.Clear();
            }
        }

        internal void Record(ulong hero, int tick, int main, int request, long action)
        {
            int stage = action switch
            {
                JadeStaffPolicy.ActionJadeB2Guid => 0,
                JadeStaffPolicy.ActionJadeB2124Guid => 1,
                JadeStaffPolicy.ActionJadeB2124KicksGuid => 2,
                _ => -1
            };
            if (stage < 0 || tick < 0 || hero == 0 || main == 0) return;
            lock (_ticks)
            {
                int cycle = _last.Cycle;
                if (_last.Hero != hero || _last.Action != action || _last.Request != request || _last.Damage != main)
                {
                    cycle = _next[stage];
                    _next[stage] = (cycle + 1) % 12;
                }
                _last = _ticks[tick % _ticks.Length] = new Entry(hero, tick, main, request, action, cycle);
            }
        }

        internal bool TryConfirm(ulong hero, int tick, int main, int sub, bool blocked, long amount, out JadeImpactCue cue)
        {
            cue = default;
            if (hero == 0 || main == 0 || tick < 0 || (uint)sub >= 3 || (!blocked && amount <= 0)) return false;
            lock (_ticks)
            {
                var e = _ticks[tick % _ticks.Length];
                if (e.Tick != tick || e.Hero != hero || e.Damage != main) return false;
                bool vault = e.Action == JadeStaffPolicy.ActionJadeB2124KicksGuid;
                if (e.Action == JadeStaffPolicy.ActionJadeB2124Guid && sub > 1) return false;
                bool foot = vault && sub > 0;
                if (blocked && foot) return false;
                if (!_heard.TryPlay(e.Action, e.Request, sub)) return false;

                // Select by authored sub-ID, never by number of contacts so far. A missed
                // jab does not downgrade the next one. Both extra-heavy variants share the
                // same three takes, with a shorter decay for the middle contact.
                var sound = blocked ? JadeImpact.Guard :
                    foot ? (sub == 1 ? JadeImpact.Boot : JadeImpact.Finish) :
                    e.Action == JadeStaffPolicy.ActionJadeB2Guid && sub == 0 ? JadeImpact.Heavy :
                    e.Action == JadeStaffPolicy.ActionJadeB2Guid && sub == 1 ? JadeImpact.Crack : JadeImpact.Strong;
                int variant = foot ? (e.Cycle + sub - 1) % 4 : (e.Cycle + sub + (vault ? 1 : 0)) % 3;
                cue = new JadeImpactCue(e.Action, e.Request, sound, variant);
                return true;
            }
        }
    }
}
