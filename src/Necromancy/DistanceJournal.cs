using System;
using System.Collections.Generic;
using Il2CppQuantum;

namespace Necromancy;

public sealed partial class NecromancyMod
{
    private static (IntPtr Storage, IntPtr Manager) _distanceContext;
    private static readonly Dictionary<IntPtr, (RaiseMinionActionData Asset, long Guid, long Original, long Scaled)> TeleportWritten = new();

    private static void SelectDistanceContext(IntPtr storage, IntPtr manager)
    {
        if (_distanceContext == (storage, manager)) return;
        RetireTeleportDistances("context");
        _distanceContext = (storage, manager);
    }

    private static void RetireTeleportDistances(string reason)
    {
        int rows = TeleportWritten.Count, restored = 0;
        foreach (var row in TeleportWritten.Values)
            try
            {
                if (row.Asset == null || row.Asset.Guid.Value != row.Guid) continue;
                var d = row.Asset.MaxDistanceBeforeTeleport;
                if (d.RawValue != row.Scaled) continue;
                d.RawValue = row.Original; row.Asset.MaxDistanceBeforeTeleport = d;
                ++restored;
            }
            catch (Exception e) { Error("retire-distance", e); }
        TeleportWritten.Clear(); _distanceContext = default;
        if (rows != 0) Write($"distance retire reason={reason} rows={rows} restored={restored} remaining={TeleportWritten.Count}");
    }
}
