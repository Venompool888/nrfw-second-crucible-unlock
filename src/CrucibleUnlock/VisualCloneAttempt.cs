using System;

namespace CrucibleUnlock
{
    // One budget per actor in the current pool/context. A failed preparation never owns a published root.
    internal sealed class VisualCloneAttempt
    {
        private int _attempts;
        private long _next;
        internal bool TryBegin(long now)
        {
            if (_attempts >= 3 || now < _next) return false;
            ++_attempts;
            _next = now + 1000;
            return true;
        }
        internal static void Prepare<T>(T copy, Action<T> prepare, Action<T> destroy) where T : class
        {
            try { prepare(copy); }
            catch { destroy(copy); throw; }
        }
    }
}
