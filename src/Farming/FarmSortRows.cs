using System;
using Nrfw;

namespace Farming;

internal sealed class FarmSortRows
{
    internal readonly ViewOwnership Rows = new();
    internal IntPtr Map { get; private set; }

    internal void Select(IntPtr map, Action<Exception> error)
    {
        if (Map == map) return;
        if (!Rows.Release(error)) throw new InvalidOperationException("previous item sort rows still owned");
        Map = map;
    }
}
