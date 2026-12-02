using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace TownEconomy;

public sealed partial class TownEconomyMod
{
    // Other owners publish independent roots. Mask only equivalent unconditional rows while
    // native restock consumes the composed graph; never delete another publisher's stock.
    private sealed class RestockScope
    {
        internal readonly List<(RewardVendorTableData Table, Il2CppReferenceArray<VendorTableData.VendorTableItem> Old,
            Il2CppReferenceArray<VendorTableData.VendorTableItem> Visible)> Changes = new();
        internal int Applied;
    }

    private static void BeforeRestock(Frame __0, out RestockScope __state)
    {
        __state = null;
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            if (!_enabled || !_enableVendorTier4 || __0 == null || !__0.IsVerified || !Nrfw.FrameWriteGate.Allows(__0)) return;
            var scope = new RestockScope();
            var template = CopyUnconditionalStockConditions(__0).Pointer;
            foreach (var vendor in TownEconomyPolicy.VendorTier4Specs)
            foreach (var id in vendor.HighTierStockTableGuids)
            {
                var table = FindAsset<RewardVendorTableData>(__0, id);
                var old = table?.Items;
                if (old == null || old.Length == 0 || !(table.AdditionalTables?.Length > 0)) continue;
                var inherited = new HashSet<long>();
                var visited = new HashSet<long> { id };
                void Collect(RewardVendorTableData node)
                {
                    var links = node.AdditionalTables;
                    if (links == null) return;
                    foreach (var link in links)
                    {
                        if (!visited.Add(link.Id.Value)) continue;
                        var parent = FindAsset<RewardVendorTableData>(__0, link.Id.Value);
                        if (parent == null) continue;
                        if (parent.Items is { } items)
                            foreach (var row in items)
                                if (row?.Conditions?.Pointer == template && row.Item != null) inherited.Add(row.Item.ItemData.Id.Value);
                        Collect(parent);
                    }
                }
                Collect(table);
                var keep = old.Where(row => row?.Conditions?.Pointer != template || row.Item == null || !inherited.Contains(row.Item.ItemData.Id.Value)).ToArray();
                if (keep.Length != old.Length) scope.Changes.Add((table, old, new(keep)));
            }
            __state = scope;
            foreach (var change in scope.Changes)
            {
                scope.Applied++;
                change.Table.Items = change.Visible;
                if (change.Table.Items.Pointer != change.Visible.Pointer) throw new InvalidOperationException("restock projection readback");
            }
            if (scope.Applied > 0) Write("restock projection tables=" + scope.Applied + " frame=" + __0.Number);
        }
        catch (Exception e) { AfterRestock(__state); __state = null; LogError("restock-projection", e); }
    }

    private static void AfterRestock(RestockScope __state)
    {
        if (Nrfw.ProcessLifetime.IsQuitting || __state == null) return;
        while (__state.Applied > 0)
        {
            var c = __state.Changes[--__state.Applied];
            try { if (c.Table.Items?.Pointer == c.Visible.Pointer) c.Table.Items = c.Old; }
            catch (Exception e) { LogError("restock-restore", e); }
        }
    }
}
