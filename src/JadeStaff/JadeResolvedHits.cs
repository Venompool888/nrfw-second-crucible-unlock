#nullable enable
using System;

namespace NRFWJadeStaff
{
    internal enum JadeImpact { None, Heavy, Crack, Strong, Guard, Boot, Finish }
    internal readonly record struct JadeImpactCue(long Action, int Request, JadeImpact Sound, int Variant);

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
