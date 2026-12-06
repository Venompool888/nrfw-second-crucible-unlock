namespace Necromancy
{
    // Main-thread cadence for non-negative monotonic frame counters or wall-clock ticks.
    internal struct NecromancyIntervalGate
    {
        private long _next;

        internal bool TryTake(long now, int interval)
        {
            if (now < _next) return false;
            _next = now + interval;
            return true;
        }

        internal void Advance(long now, int interval) => _next = now + interval;
    }
}
