using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using UnityEngine;

namespace Necromancy;

internal sealed class LookReleaseBatch : System.IDisposable
{
    private readonly RaisedMinionVisualEffect effect;
    private readonly GameObject viewRoot;
    internal LookReleaseBatch(RaisedMinionVisualEffect effect, GameObject viewRoot)
    { this.effect = effect; this.viewRoot = viewRoot; }
    private Dictionary<int, Material> candidates;
    internal int Destroyed { get; private set; }
    internal int Adopted { get; private set; }
    internal void Detach(Material m) { if (m != null) (candidates ??= new())[m.GetInstanceID()] = m; }
    public void Dispose()
    {
        var detached = candidates;
        if (detached == null) return;
        candidates = null;
        var stock = effect != null ? effect.m_renderers : null;
        if (stock != null)
            foreach (var r in stock) { CheckSlots(r); if (detached.Count == 0) return; }
        if (viewRoot != null)
            foreach (var r in viewRoot.GetComponentsInChildren<Renderer>(true))
            { CheckSlots(r); if (detached.Count == 0) return; }
        foreach (var m in detached.Values) { Object.Destroy(m); ++Destroyed; }

        void CheckSlots(Renderer r)
        {
            var slots = r != null ? r.sharedMaterials : null;
            if (slots == null) return;
            foreach (var material in slots)
                if (material != null && detached.Remove(material.GetInstanceID())) ++Adopted;
        }
    }
}

internal sealed class LookSlotLifetime
{
    private readonly LookCopies<Material> copies = new();
    internal int Released { get; private set; }
    private static int Id(Material m) => m != null ? m.GetInstanceID() : 0;

    internal Il2CppReferenceArray<Material> Read(Renderer renderer, bool instantiate)
    {
        var before = renderer.sharedMaterials;
        if (!instantiate) return before;
        var after = renderer.materials;
        // An unchanged slot was already private before our getter. It is borrowed, never ours to destroy.
        for (int i = 0; before != null && after != null && i < before.Length && i < after.Length; ++i)
            copies.Observe(Id(before[i]), before[i], Id(after[i]), after[i]);
        return after;
    }

    internal void Reconcile(Renderer renderer, bool retire, LookReleaseBatch batch)
    {
        var slots = renderer != null ? renderer.sharedMaterials : null;
        var attached = new HashSet<int>();
        if (slots != null)
        {
            bool changed = false;
            for (int i = 0; i < slots.Length; ++i)
                if (retire && copies.Original(Id(slots[i]), out var original)) { slots[i] = original; changed = true; }
            if (changed) { renderer.sharedMaterials = slots; slots = renderer.sharedMaterials; }
            foreach (var slot in slots) attached.Add(Id(slot));
        }
        Released += copies.ReleaseDetached(attached, batch.Detach);
    }
}
