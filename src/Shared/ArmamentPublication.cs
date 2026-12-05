using System;
using System.Collections.Generic;
using Il2CppQuantum;

namespace Nrfw;

// Synchronous content-init postfix, one spec at a time. Never shift another storage index.
internal sealed class ArmamentPublication : IDisposable
{
    private readonly Stack<Action> _undo = new();
    private readonly Action<string> _log;
    internal ArmamentPublication(Action<string> log) => _log = log;
    internal void Undo(Action undo) => _undo.Push(undo);
    internal void Commit() => _undo.Clear();

    internal void Publish(Frame f, AssetObject asset, AssetGuid id)
    {
        var db = f.DynamicAssetDB;
        if (db.FindAsset(id) != null) throw new InvalidOperationException("dynamic collision: " + id.Value);
        Undo(() =>
        {
            if (db.FindAsset(id)?.Pointer != asset.Pointer) return;
            db.DisposeAsset(id);
            if (db.FindAsset(id)?.Pointer == asset.Pointer) throw new InvalidOperationException("DisposeAsset " + id.Value);
        });
        f.AddAsset(asset, id);
        if (db.FindAsset(id)?.Pointer != asset.Pointer || asset.Guid.Value != id.Value)
            throw new InvalidOperationException("AddAsset readback: " + id.Value);
    }

    internal void BeforeRow<T>(InstanceDataStorageSystem.Storage<T> slot, long id, T expected) where T : Il2CppSystem.Object
    {
        var lookup = slot.m_lookup;
        var list = slot.m_storage;
        int tail = list.Count;
        if (lookup.ContainsKey(id)) throw new InvalidOperationException("storage collision: " + id);
        Undo(() =>
        {
            if (!lookup.TryGetValue(id, out int index)) return;
            if (!ViewOwnership.CanUndoTail(tail, index, list.Count, index == list.Count && index > 0 && list[index - 1]?.Pointer == expected.Pointer))
                throw new InvalidOperationException("storage tail changed: " + id);
            if (list.Count > tail) list.RemoveAt(tail);
            lookup.Remove(id);
            if (lookup.ContainsKey(id) || list.Count != tail) throw new InvalidOperationException("storage rollback: " + id);
        });
    }

    public void Dispose()
    {
        while (_undo.Count != 0)
        {
            try { _undo.Pop()(); }
            catch (Exception e) { _log("SIM rollback FAILED: " + e.Message); }
        }
    }
}
