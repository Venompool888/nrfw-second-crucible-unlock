using System;
using System.Collections.Generic;
using Il2CppQuantum;

namespace Nrfw;

// Simulation-thread ledger, owned by one world. A purchase after successful delivery is not a shortage.
internal sealed class ShopDelivery
{
    private sealed class Row { internal EntityRef Pending; internal bool Done; internal int Faults; }
    private readonly Dictionary<(long, long), Row> _rows = new();
    internal bool Fill(Frame f, long activity, long guid, int wanted, Func<int, EntityRef> create,
        Action<EntityRef> prepare, Action<string> log, Action<string, Exception> error)
    {
        if (!_rows.TryGetValue((activity, guid), out var row)) _rows.Add((activity, guid), row = new Row());
        if (row.Done || row.Faults >= 3) return row.Done;
        try
        {
            if (!FrameWriteGate.Allows(f)) return false;
            var storage = f.InstanceDataStorage;
            if (storage.m_storageRuntimeActivity?.m_lookup?.ContainsKey(activity) != true) return false;
            var shelf = storage.Resolve(new RuntimeActivityId { InternalId = activity }).Get(f)?.GetInventoryEntity(f) ?? default;
            if (!shelf.IsValid || InventoryAPI.GetInventoryEntity(f, shelf).Raw != shelf.Raw) return false;
            var id = new AssetRefHeroItemData { Id = new AssetGuid { Value = guid } };
            int before = InventoryAPI.GetItemMatchingCount(f, shelf, id, false), after = before;
            if (before < wanted)
            {
                if (!row.Pending.IsValid) row.Pending = create(wanted - before);
                if (!row.Pending.IsValid) return false;
                prepare?.Invoke(row.Pending);
                InventoryAPI.TransferCount(f, shelf, row.Pending, wanted - before, NewInventoryItemSource.Loot, true, false, false);
                after = InventoryAPI.GetItemMatchingCount(f, shelf, id, false);
                if (after < wanted) return false;
            }
            row.Done = true;
            row.Pending = default;
            log($"shelf confirmed activity={activity} shelf={shelf.Raw} item={guid} before={before} after={after}");
            return true;
        }
        catch (Exception e)
        {
            ++row.Faults;
            error($"shelf activity={activity} item={guid} faults={row.Faults}/3", e);
            return false;
        }
    }
}
