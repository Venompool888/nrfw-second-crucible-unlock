using System;
using System.Collections;
using System.Collections.Generic;
using MelonLoader;
using Il2CppMoon.TheLoop;
using Il2Cpp;
using Il2CppQuantum;
using Visit = System.Action<Il2Cpp.HeroItemDataAsset,System.Action<System.Action,System.Func<bool>,System.Action>>;

namespace Nrfw;

// Unity thread only. Never put dynamic rows in the static QDB enumeration.
internal sealed class ResolverViews
{
    private sealed class Pending
    {
        internal ViewOwnership Rows;
        internal Action Destroy;
        internal long Next;
        internal int Attempts;
    }
    private readonly List<Pending> _pending = new();
    private readonly Action<Exception> _error;
    private string _providerKey;
    private bool _visiting;
    internal void Bind(string name, Action pump, Func<IntPtr> storage, Func<RuntimeAssetResolutionContext> context, Action<Visit> enumerate)
    {
        _providerKey = "NRFW.SessionViews." + name;
        AppDomain.CurrentDomain.SetData(_providerKey, (Action<Visit>)(visit =>
        {
            if (ProcessLifetime.IsQuitting || _visiting) return;
            _visiting = true;
            try
            {
                pump();
                if (visit == null) return;
                var live = LiveStorage();
                var ctx = context();
                if (ctx == null || ctx.Pointer != Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer || live == null || live == IntPtr.Zero || live != storage()) return;
                enumerate((wrapper, insert) =>
                {
                    if (wrapper != null && ctx.m_loadedWrappers.TryGetValue(wrapper.AssetGuid, out var found) && found?.Pointer == wrapper.Pointer)
                        visit(wrapper, insert);
                });
            }
            finally { _visiting = false; }
        }));
    }
    private readonly Func<bool> _storageReadBlocked;
    private readonly Action<Exception> _storageError;
    internal ResolverViews(Action<Exception> error, Func<bool> storageReadBlocked = null, Action<Exception> storageError = null)
    {
        _error = error;
        _storageReadBlocked = storageReadBlocked;
        _storageError = storageError ?? error;
    }

    // Null = unreadable; zero = positively detached. Neither permits new registration.
    internal IntPtr? LiveStorage(ViewFrame captured = null)
    {
        try
        {
            if (_storageReadBlocked?.Invoke() == true) return null;
            var v = captured ?? ViewFrame.Active;
            if (v == null || v.IsDisposed) return IntPtr.Zero;
            var handle = v.SessionHandler?.Item1?.CurrentlyBoundHandle;
            if (handle == null || handle.SessionHasManualDestructionInProgress()) return IntPtr.Zero;
            if (!handle.GameStarted) return null;
            var frame = v.GetQtnVerified();
            if (frame?.Game == null || frame.Game.Pointer != handle.Game?.Pointer) return null;
            return frame.InstanceDataStorage?.Pointer;
        }
        catch (Exception e) { _storageError(e); return null; }
    }

    internal bool CanInsert(RuntimeAssetResolutionContext ctx, AssetGuid id)
    {
        foreach (var entry in _pending) if (entry.Rows.Conflicts(ctx.Pointer, id.Value)) return false;
        var loading = ctx.m_wrappersBeingLoaded;
        bool inFlight = loading == null || loading.ContainsKey(id);
        bool cached = ctx.m_loadedWrappers.TryGetValue(id, out var wrapper);
        var decision = ViewOwnership.LoadDecision(inFlight, cached, wrapper is not null, ctx.m_assetByGuid.ContainsKey(id));
        if (decision == WrapperLoad.Foreign) throw new InvalidOperationException("foreign resolver row " + id.Value);
        return decision != WrapperLoad.Wait;
    }

    internal static void Insert(ViewOwnership rows, RuntimeAssetResolutionContext ctx, AssetGuid id, AssetObject data, AssetBase wrapper)
    {
        var assets = ctx.m_assetByGuid;
        var wrappers = ctx.m_loadedWrappers;
        rows.Keys.Add((ctx.Pointer,id.Value));
        rows.Insert(() => assets.Add(id, data), () => assets.TryGetValue(id, out var v) && v?.Pointer == data.Pointer, () => assets.Remove(id));
        if (wrappers.TryGetValue(id, out var old))
        {
            if (old is not null || ctx.m_wrappersBeingLoaded.ContainsKey(id)) throw new InvalidOperationException("wrapper changed: " + id.Value);
            wrappers.Remove(id); // completed null result; never replace a foreign non-null wrapper
        }
        rows.Insert(() => wrappers.Add(id, wrapper), () => wrappers.TryGetValue(id, out var v) && v?.Pointer == wrapper.Pointer, () => wrappers.Remove(id));
        // A UI collection may have initialized while its template was still loading. Replay
        // candidate discovery next Unity update, after the caller completes readback.
        AppDomain.CurrentDomain.SetData("NRFW.SessionViews.Changed", new object());
    }

    internal void Retire(ViewOwnership rows, Action destroy) => _pending.Add(new Pending {Rows=rows, Destroy=destroy});

    internal bool Drain()
    {
        if (ProcessLifetime.IsQuitting)
        {
            _pending.Clear();
            return true;
        }
        long now = Environment.TickCount64;
        for (int i = _pending.Count - 1; i >= 0; --i)
        {
            var entry = _pending[i];
            if (now < entry.Next) continue;
            entry.Next = now + ViewOwnership.RetryDelay(entry.Attempts++);
            if (!entry.Rows.Release(_error)) continue;
            try { entry.Destroy(); _pending.RemoveAt(i); }
            catch (Exception e) { _error(e); }
        }
        return _pending.Count == 0;
    }

    internal void Finish()
    {
        if (_providerKey != null) AppDomain.CurrentDomain.SetData(_providerKey, null);
        if (ProcessLifetime.IsQuitting) _pending.Clear();
        else if (!Drain()) MelonCoroutines.Start(Retry());
    }

    private IEnumerator Retry()
    {
        while (!ProcessLifetime.IsQuitting)
        {
            yield return null;
            if (Drain()) yield break;
        }
        _pending.Clear();
    }
}
