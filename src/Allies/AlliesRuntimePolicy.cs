using System;
using System.Collections.Generic;

namespace Allies
{
    internal sealed record AlliesSettings(int MaxAllies, int MaxPets, float FormationRadius, float TeleportDistance, bool Brawl);

    internal readonly record struct CommandOwner(long Session, ulong Hero)
    {
        internal bool Allows(CommandOwner current, bool verified, bool offline) =>
            verified && offline && Session > 0 && Hero != 0 && this == current;
    }

    // Positions are relative to the hero; one cell spans one aggro radius.
    internal sealed class BrawlIndex
    {
        private readonly double _range;
        private readonly List<(double X, double Z)> _points = new();
        private readonly Dictionary<(int,int), List<int>> _cells = new();
        internal BrawlIndex(double range) { _range = range; }
        private (int,int) Cell(double x, double z) => ((int)Math.Floor(x / _range), (int)Math.Floor(z / _range));
        internal void Clear() { _points.Clear(); foreach (var cell in _cells.Values) cell.Clear(); }
        internal void Add(double x, double z)
        {
            var key = Cell(x,z);
            if (!_cells.TryGetValue(key, out var bucket)) _cells.Add(key, bucket = new());
            bucket.Add(_points.Count); _points.Add((x,z));
        }
        internal int Nearest(int i)
        {
            var a = _points[i]; var (cx,cz) = Cell(a.X,a.Z);
            int best = -1; double limit = _range * _range;
            for (int x = cx-1; x <= cx+1; x++)
            for (int z = cz-1; z <= cz+1; z++)
            {
                if (!_cells.TryGetValue((x,z), out var bucket)) continue;
                foreach (var j in bucket)
                {
                    if (j == i) continue;
                    var b = _points[j]; double dx = a.X-b.X, dz = a.Z-b.Z, sq = dx*dx + dz*dz;
                    if (sq < limit || (sq == limit && j < best)) { best = j; limit = sq; }
                }
            }
            return best;
        }
    }

    // Keep the first stack and aggregate subsequent faults, even across isolated successes.
    internal sealed class CallbackFaults
    {
        private sealed class State { internal int Streak, Total; }
        private readonly Dictionary<string, State> _sites = new();
        internal bool Disabled(string site)
        {
            lock (_sites) return _sites.TryGetValue(site, out var state) && state.Streak >= 8;
        }
        internal void Success(string site)
        {
            lock (_sites) if (_sites.TryGetValue(site, out var state) && state.Streak < 8) state.Streak = 0;
        }
        internal void Reset() { lock (_sites) _sites.Clear(); }
        internal string Failure(string site, Exception exception)
        {
            lock (_sites)
            {
                if (!_sites.TryGetValue(site, out var state)) _sites.Add(site, state = new());
                if (state.Streak >= 8) return null;
                ++state.Streak;
                if (++state.Total == 1) return site + " ERROR " + exception;
                if (state.Streak == 8) return site + " DISABLED suppressed=" + (state.Total - 1);
                if ((state.Total & 127) == 0) return site + " suppressed=" + (state.Total - 1);
                return null;
            }
        }
    }
}
