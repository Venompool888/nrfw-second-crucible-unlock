#nullable enable
using System;

namespace NRFWJadeStaff
{
    // Observations only. A registered sub-ID can be blocked or absorbed. A concurrent health
    // change is a net delta on the selected target, never used to award damage or play an impact.
    internal sealed class JadeContactTrace
    {
        private readonly int[] _remaining = { 5, 5, 12 };
        private readonly long?[] _drop = new long?[3];
        private JadeActionTimingSpec? _spec;
        private int _stage, _request, _tick, _sampled, _registered, _observable, _lastFrame;
        private ulong _target;
        private long? _health;

        internal bool Active => _spec != null;
        internal bool Matches(long action, int request) => _spec?.ActionGuid == action && _request == request;

        internal static int Match(int gameFrame, int main, int eventFrame, int eventMain, int sub) =>
            gameFrame == eventFrame && main != 0 && main == eventMain && (uint)sub < 3 ? 1 << sub : 0;

        internal void Begin(JadeActionTimingSpec spec, int request)
        {
            _stage = spec.ActionGuid == JadeStaffPolicy.ActionJadeB2Guid ? 0 :
                spec.ActionGuid == JadeStaffPolicy.ActionJadeB2124Guid ? 1 : 2;
            if (_remaining[_stage] == 0) return;
            _spec = spec;
            _request = request;
            _tick = -1;
            _target = 0;
            _health = null;
            _sampled = _registered = _observable = _lastFrame = 0;
            Array.Clear(_drop);
        }

        internal void Sample(int tick, long time, ulong target, int? currentIds, long? health)
        {
            if (_spec == null || tick <= _tick) return;
            _lastFrame = (int)Math.Round(time * (double)JadeStaffPolicy.TargetFramerate / JadeStaffPolicy.RawFpOne);
            foreach (var hit in _spec.HitWindows)
            {
                if (time < JadeStaffPolicy.FrameToRawFP(hit.StartFrame) || time >= JadeStaffPolicy.FrameToRawFP(hit.EndFrame + 1)) continue;
                int bit = 1 << hit.SubDamageId;
                _sampled |= bit;
                if (currentIds.HasValue) _observable |= bit;
            }

            int ids = currentIds.GetValueOrDefault() & ((1 << _spec.HitWindows.Length) - 1);
            int added = ids & ~_registered;
            if (added != 0 && ids == added && (ids & (ids - 1)) == 0 &&
                tick == _tick + 1 && target != 0 && target == _target && _health.HasValue && health.HasValue)
                _drop[ids == 1 ? 0 : ids == 2 ? 1 : 2] = Math.Max(0, _health.Value - health.Value);
            _registered |= ids;
            _tick = tick;
            _target = target;
            _health = health;
        }

        internal string? End()
        {
            var spec = _spec;
            _spec = null;
            if (spec == null || (_sampled | _registered) == 0) return null;
            --_remaining[_stage];
            string Drop(int i) => _drop[i]?.ToString() ?? "?";
            string third = spec.HitWindows.Length == 3 ? "/" + Drop(2) : "";
            return $"Studio contact clip={spec.ClipId} req={_request} lastF={_lastFrame} sampled={_sampled} " +
                $"observable={_observable} registered={_registered} hpDropRaw={Drop(0)}/{Drop(1)}{third}";
        }
    }
}
