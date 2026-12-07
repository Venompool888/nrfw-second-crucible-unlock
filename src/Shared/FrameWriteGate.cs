using System;
using System.Collections.Generic;
using Il2CppQuantum;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Row = Il2CppQuantum.VendorTableData.VendorTableItem;

namespace Nrfw;

internal static class FrameWriteGate
{
    private const int StockLimit = 64;
    private sealed class Receipt
    {
        internal IntPtr Key;
        internal VendorTableData Table;
        internal Dictionary<IntPtr, Row> Rows = new();
    }
    private static readonly List<Receipt> Stock = new();
    private static long _capacityWarning, _retireWarning;

    private static void Warn(ref long next, Action<string> log, string text)
    {
        long now = Environment.TickCount64;
        if (now < next) return;
        next = now + 30000;
        log?.Invoke(text);
    }

    // A setter may throw on either side of the write. Intersect the previous receipt with
    // the live table before accepting another batch; never forget a still-visible owned row.
    private static Dictionary<IntPtr, Row> Visible(Receipt rec)
    {
        var live = new Dictionary<IntPtr, Row>();
        var items = rec.Table.Items;
        for (int i = 0; items != null && i < items.Length; ++i)
        {
            var row = items[i];
            if (row != null && rec.Rows.ContainsKey(row.Pointer)) live[row.Pointer] = row;
        }
        return live;
    }

    internal static void PublishStock(VendorTableData table, Il2CppReferenceArray<Row> items, int kept, Action<string> log = null)
    {
        if (ProcessLifetime.IsQuitting) return;
        var key = table.Pointer;
        var rec = Stock.Find(r => r.Key == key);
        var owned = rec == null ? new Dictionary<IntPtr, Row>() : Visible(rec);
        var next = new Dictionary<IntPtr, Row>();
        if (owned.Count != 0)
            for (int i = 0; i < kept; ++i)
            {
                var row = items[i];
                if (row != null && owned.ContainsKey(row.Pointer)) next[row.Pointer] = row;
            }
        for (int i = kept; i < items.Length; ++i)
        {
            var row = items[i];
            next[row.Pointer] = owned[row.Pointer] = row;
        }
        if (rec == null && owned.Count != 0)
        {
            if (Stock.Count == StockLimit)
            {
                var oldest = Stock[0];
                try { RemoveRows(oldest); }
                catch (Exception)
                {
                    Warn(ref _capacityWarning, log, $"stock capacity={StockLimit} oldest={oldest.Key} admission=blocked table={key}");
                    throw; // Do not orphan old rows or write an untracked new table.
                }
                Stock.RemoveAt(0);
                Warn(ref _capacityWarning, log, $"stock capacity={StockLimit} evicted={oldest.Key} table={key}");
            }
            rec = new Receipt { Key = key, Table = table };
            Stock.Add(rec);
        }
        if (rec != null) rec.Rows = owned;
        table.Items = items;
        if (rec == null) return;
        if (table.Items?.Pointer != items.Pointer) throw new InvalidOperationException($"stock publish readback failed table={key}");
        rec.Rows = next;
        if (next.Count == 0) Stock.Remove(rec);
    }

    private static int RemoveRows(Receipt rec)
    {
        var items = rec.Table.Items;
        if (items == null) return 0;
        var keep = new List<Row>();
        for (int j = 0; j < items.Length; ++j)
        {
            var row = items[j];
            if (row == null || !rec.Rows.ContainsKey(row.Pointer)) keep.Add(row);
        }
        int removed = items.Length - keep.Count;
        if (removed != 0)
        {
            rec.Table.Items = new Il2CppReferenceArray<Row>(keep.ToArray());
            if (Visible(rec).Count != 0) throw new InvalidOperationException("stock retire readback failed");
        }
        return removed;
    }

    internal static void RetireStock(Action<string> log)
    {
        if (ProcessLifetime.IsQuitting)
        {
            Stock.Clear();
            return;
        }
        int before = Stock.Count, removed = 0;
        for (int i = Stock.Count - 1; i >= 0; --i)
        {
            try { removed += RemoveRows(Stock[i]); Stock.RemoveAt(i); }
            catch (Exception e) { Warn(ref _retireWarning, log, $"stock retire pending: table={Stock[i].Key} {e.Message}"); }
        }
        if (before != Stock.Count) log($"stock retire tables={before} removed={removed} pending={Stock.Count} capacity={StockLimit}");
    }

    internal static bool Allows(Frame f)
    {
        if (ProcessLifetime.IsQuitting) return false;
        var game = f?.Game;
        var storage = f?.InstanceDataStorage;
        return game != null && storage != null && ExcavationModeGate.IsConfirmedOfflineSession(game.Pointer, storage.Pointer, game.IsOffline);
    }
}
