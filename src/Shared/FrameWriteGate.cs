using System;
using System.Collections.Generic;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Nrfw;

internal static class FrameWriteGate
{
    // Simulation-thread restock tables outlive Frame. Remember only the rows actually appended,
    // not an old whole array (several plugins share a vendor). Retire before the next content init.
    private static readonly List<(VendorTableData Table, List<VendorTableData.VendorTableItem> Added)> Stock = new();

    internal static void PublishStock(VendorTableData table, Il2CppReferenceArray<VendorTableData.VendorTableItem> items, int kept)
    {
        if (ProcessLifetime.IsQuitting) return;
        var added = new List<VendorTableData.VendorTableItem>();
        for (int i = kept; i < items.Length; ++i) added.Add(items[i]);
        if (added.Count > 0) Stock.Add((table, added));
        table.Items = items;
    }

    internal static void RetireStock(Action<string> log)
    {
        if (ProcessLifetime.IsQuitting)
        {
            Stock.Clear();
            return;
        }
        for (int i = Stock.Count - 1; i >= 0; --i)
        {
            try
            {
                var (table, added) = Stock[i];
                var items = table.Items;
                if (items != null)
                {
                    var keep = new List<VendorTableData.VendorTableItem>();
                    for (int j = 0; j < items.Length; ++j)
                    {
                        var row = items[j];
                        if (row == null || !added.Exists(owned => owned.Pointer == row.Pointer)) keep.Add(row);
                    }
                    if (keep.Count != items.Length) table.Items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(keep.ToArray());
                }
                Stock.RemoveAt(i);
            }
            catch (Exception e) { log("stock retire pending: " + e.Message); }
        }
    }

    internal static bool Allows(Frame f)
    {
        if (ProcessLifetime.IsQuitting) return false;
        var game = f?.Game;
        var storage = f?.InstanceDataStorage;
        return game != null && storage != null && ExcavationModeGate.IsConfirmedOfflineSession(game.Pointer, storage.Pointer, game.IsOffline);
    }
}
