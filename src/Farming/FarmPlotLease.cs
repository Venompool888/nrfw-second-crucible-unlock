using System;
using Il2CppQuantum;
using Nrfw;

namespace Farming;

// Keep the static row resolvable until deferred native destruction actually finishes.
internal sealed class FarmPlotLease
{
    internal readonly ArmamentPublication Row;
    internal EntityRef Entity;
    private bool _queued;
    private bool _rowFailed;
    internal FarmPlotLease(Action<string> log) => Row = new ArmamentPublication(message => { _rowFailed = true; log(message); });
    internal bool Rollback(Frame f)
    {
        if (Entity.IsValid && f.Exists(Entity))
        {
            if (!_queued && EntityRefExtensions.ExistsAndNotPendingDestruction(Entity, f)) f.Destroy(Entity);
            _queued = !EntityRefExtensions.ExistsAndNotPendingDestruction(Entity, f);
            if (!_queued) throw new InvalidOperationException("plot destroy not accepted: " + Entity.Raw);
            if (f.Exists(Entity)) return false;
        }
        Row.Dispose();
        if (_rowFailed) throw new InvalidOperationException("plot row quarantined: " + Entity.Raw);
        return true;
    }
}
