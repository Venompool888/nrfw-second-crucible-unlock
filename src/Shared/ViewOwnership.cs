using System;
using System.Collections.Generic;

namespace Nrfw;

// Single writer. Each closure refers to the original collection, key and native identity.
internal enum WrapperLoad { Wait, Foreign, ReplaceNull, Insert }

internal sealed class ViewOwnership
{
    private readonly List<(Func<bool> Matches, Action Remove)> _owned = new();
    internal readonly HashSet<(IntPtr Resolver, long Key)> Keys = new();
    internal static int RetryDelay(int attempt) => Math.Min(30000, 100 << Math.Clamp(attempt, 0, 9));
    internal static WrapperLoad LoadDecision(bool loading, bool cached, bool nonNull, bool assetCollision) => loading ? WrapperLoad.Wait :
        assetCollision || nonNull ? WrapperLoad.Foreign : cached ? WrapperLoad.ReplaceNull : WrapperLoad.Insert;
    internal bool Conflicts(IntPtr resolver, long key) => Keys.Contains((resolver,key));
    internal int Count => _owned.Count;

    // Storage.Add writes its one-based lookup before appending the row. Both partial and
    // complete insertions can be undone, but never remove a foreign or non-tail row.
    internal static bool CanUndoTail(int before, int index, int count, bool identityMatches) =>
        index == before + 1 && (count == before || (count == index && identityMatches));

    internal void Insert(Action insert, Func<bool> matches, Action remove)
    {
        insert(); // A collision, even with the same value, confers no ownership.
        _owned.Add((matches, remove));
    }

    internal bool Release(Action<Exception> report)
    {
        for (int i = Count - 1; i >= 0; --i)
        {
            try
            {
                var row = _owned[i];
                if (row.Matches()) row.Remove();
                if (row.Matches()) throw new InvalidOperationException("owned row still present after removal");
                _owned.RemoveAt(i);
            }
            catch (Exception e) { report(e); }
        }
        return Count == 0;
    }
}
