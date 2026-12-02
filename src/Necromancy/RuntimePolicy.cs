using System.Collections.Concurrent;

namespace Necromancy;

internal static class RuntimePolicy
{
    internal static bool Distribute(bool enabled, bool ruleEnabled) => enabled && ruleEnabled;
}

internal sealed class RuntimeFaults
{
    private readonly ConcurrentDictionary<string, int> _counts = new();
    internal bool Off(string site) => _counts.TryGetValue(site, out int n) && n >= 5;
    internal bool Fail(string site) => _counts.AddOrUpdate(site, 1, (_, n) => n < 6 ? n + 1 : n) is 1 or 5;
    internal void Clear() => _counts.Clear();
}
