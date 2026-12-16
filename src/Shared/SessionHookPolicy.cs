using System;
using System.Collections.Concurrent;
using System.Threading;

namespace Nrfw
{
    // Each plugin compiles its own table. Dropping the table re-arms all sites for a new world.
    internal static class HookFaults
    {
        private sealed class Site { internal int Run, Suppressed; internal long Last; internal bool Reported; }
        private static ConcurrentDictionary<string, Site> _sites = new();
        internal static void Reset() => Interlocked.Exchange(ref _sites, new());
        internal static bool Disabled(string key) => _sites.TryGetValue(key, out var s) && Volatile.Read(ref s.Run) >= 30;
        internal static void Success(string key)
        {
            if (_sites.TryGetValue(key, out var s)) lock (s) { if (s.Run < 30) s.Run = 0; }
        }
        internal static void Fail(string key, Exception error, Action<string> log)
        {
            var s = _sites.GetOrAdd(key, static _ => new());
            lock (s)
            {
                if (s.Run >= 30) return;
                ++s.Run;
                long now = Environment.TickCount64;
                if (!s.Reported) { s.Reported = true; s.Last = now; log(key + " failed: " + error); }
                else if (++s.Suppressed > 0 && (now - s.Last >= 10000 || s.Run == 30))
                {
                    log(key + (s.Run == 30 ? " DISABLED" : " failed") + "; suppressed=" + s.Suppressed);
                    s.Last = now; s.Suppressed = 0;
                }
            }
        }
    }

    internal sealed record ActorStamp(long Generation, ulong Hero)
    {
        internal bool Allows(ActorStamp current, bool verified, bool solo) =>
            verified && solo && Hero != 0 && ReferenceEquals(this, current);
    }
}
