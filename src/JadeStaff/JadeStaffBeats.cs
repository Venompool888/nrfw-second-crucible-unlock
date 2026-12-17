#nullable enable
using System;

namespace NRFWJadeStaff
{
    internal enum JadeTone { Jab1, Jab2, Jab3, Sweep, Spin, LowSweep, Kick, Cartwheel, Away }
    internal enum JadeOrigin { TipA, TipB, RightFoot, LeftFoot }

    internal sealed class JadeBeatPlayback
    {
        private readonly (long Action, int Request, int Mask)[] _recent = new (long, int, int)[4];
        private int _next;

        internal void Clear()
        {
            Array.Clear(_recent);
            _next = 0;
        }

        internal bool TryPlay(long action, int request, int index)
        {
            int bit = 1 << index;
            for (int i = 0; i < _recent.Length; ++i)
            {
                ref var played = ref _recent[i];
                if (played.Action != action || played.Request != request) continue;
                if ((played.Mask & bit) != 0) return false;
                played.Mask |= bit;
                return true;
            }
            _recent[_next] = (action, request, bit);
            _next = (_next + 1) % _recent.Length;
            return true;
        }
    }

    // Inclusive start, exclusive stop, both on the local action clock.
    internal readonly record struct JadeBeat(JadeTone Tone, int Start, int Stop)
    {
        internal bool Jab => Tone is JadeTone.Jab1 or JadeTone.Jab2 or JadeTone.Jab3;
        internal bool NativeOnWeapon => Tone is not (JadeTone.Kick or JadeTone.Away);
        // Choose once at the cue. The voice stays on that end for the rest of its life.
        internal JadeOrigin Origin(int index, float reachA, float reachB) =>
            Tone == JadeTone.Kick ? (index == 1 ? JadeOrigin.RightFoot : JadeOrigin.LeftFoot) :
            !Jab && reachB > reachA ? JadeOrigin.TipB : JadeOrigin.TipA;
        internal int Cue => Tone is JadeTone.Cartwheel or JadeTone.Away ? Start
            : Tone == JadeTone.Kick ? Math.Min(Stop - 1, Start + 2)
            : Math.Max(Jab ? JadeStaffPolicy.ChargeHoldBranchFrame + 1 : 0, Start - (Jab ? 2 : 3));
        internal bool Crossed(int previous, int current) => previous < Cue && Cue <= current;
        private int GlowEnd => Tone switch
        {
            JadeTone.Jab1 => Math.Min(Stop, Start + 5),
            JadeTone.Jab2 => Math.Min(Stop, Start + 7),
            JadeTone.Jab3 => Math.Min(Stop, Start + 8),
            JadeTone.Kick => 0,
            _ => Stop
        };
        internal bool LightsStaff(float frame) => frame >= Cue && frame < GlowEnd;
    }

    // Snapshot together with the reach on action entry. No native collider reads per render.
    internal struct JadeStaffBeats
    {
        // The first three slots match sub-damage IDs. The last two are presentation
        // only. Never expose them to glow, collision or confirmed contact processing.
        internal const int MotionSlots = 5, VaultFrame = 27;
        private JadeBeat _a, _b, _c;
        internal int Count { get; private set; }
        internal readonly JadeBeat this[int i] => i == 0 ? _a : i == 1 ? _b : _c;

        internal readonly JadeBeat? Motion(int slot, in JadeStaffReach reach)
        {
            if ((uint)slot < Count) return this[slot];
            if (Count == 0) return null;
            if (slot == 3 && reach.Action == JadeStaffPolicy.ActionJadeB2124KicksGuid)
                return new JadeBeat(JadeTone.Cartwheel, VaultFrame, VaultFrame + 1);
            if (slot == 4 && reach.FoldCue is int frame) return new JadeBeat(JadeTone.Away, frame, frame + 1);
            return null;
        }

        internal static JadeStaffBeats From(JadeActionTimingSpec? spec)
        {
            if (spec == null || !JadeStudioCombo.IsStaffChain(spec)) return default;
            var beats = new JadeStaffBeats { Count = spec.HitWindows.Length };
            foreach (var hit in spec.HitWindows)
            {
                JadeTone tone = spec.ActionGuid switch
                {
                    JadeStaffPolicy.ActionJadeB2Guid => (JadeTone)hit.SubDamageId,
                    JadeStaffPolicy.ActionJadeB2124Guid => hit.SubDamageId == 0 ? JadeTone.Sweep : JadeTone.Spin,
                    _ => hit.Part == JadeHitPart.Staff ? JadeTone.LowSweep : JadeTone.Kick
                };
                beats.Set(hit.SubDamageId, new JadeBeat(tone, hit.StartFrame, hit.EndFrame + 1));
            }
            return beats;
        }

        internal void SetWindow(int index, int start, int stop)
        {
            if ((uint)index < Count && start >= 0 && stop > start)
                Set(index, this[index] with { Start = start, Stop = stop });
        }

        private void Set(int index, JadeBeat beat)
        {
            if (index == 0) _a = beat;
            else if (index == 1) _b = beat;
            else if (index == 2) _c = beat;
        }
    }
}
