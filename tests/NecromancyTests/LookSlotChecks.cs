using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Necromancy;
using UnityEngine;

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    internal sealed class Il2CppReferenceArray<T> : List<T>
    { internal int Length => Count; internal Il2CppReferenceArray(IEnumerable<T> values) : base(values) { } }
}
namespace Il2CppInterop.Runtime { internal static class Il2CppType { internal static Type Of<T>() => typeof(T); } }
namespace Il2CppMoon.Forsaken
{
    internal sealed class RaisedMinionVisualEffect { internal Renderer[] m_renderers; }
}
namespace UnityEngine
{
    internal sealed class GameObject
    {
        private readonly Renderer[] inactiveChildren;
        internal GameObject(params Renderer[] children) => inactiveChildren = children;
        internal int Scans;
        internal T[] GetComponentsInChildren<T>(bool includeInactive)
        { ++Scans; return includeInactive ? inactiveChildren.OfType<T>().ToArray() : Array.Empty<T>(); }
    }
    internal static class Resources
    {
        internal static readonly List<Renderer> All = new();
        internal static int GlobalScans;
        internal static IEnumerable<Object> FindObjectsOfTypeAll(Type t) { ++GlobalScans; return All; }
    }
    internal class Object
    {
        internal bool Destroyed;
        internal T TryCast<T>() where T : Object => this as T;
        internal static void Destroy(Object o) { if (o.Destroyed) throw new Exception("double destroy"); o.Destroyed = true; }
    }
    internal class Material : Object
    {
        private static int next;
        private readonly int id = ++next;
        internal readonly bool IsPrivate;
        internal Material(bool isPrivate = false) => IsPrivate = isPrivate;
        internal int GetInstanceID() => id;
    }
    internal class Renderer : Object
    {
        private Material[] slots;
        internal Renderer(params Material[] values) { slots = values; Resources.All.Add(this); }
        internal Il2CppReferenceArray<Material> sharedMaterials { get => new(slots); set => slots = value.ToArray(); }
        internal Il2CppReferenceArray<Material> materials
        {
            get { for (int i = 0; i < slots.Length; ++i) if (slots[i] is { IsPrivate: false }) slots[i] = new(true); return new(slots); }
        }
    }
}
internal static class LookSlotChecks
{
    private static void Reconcile(this LookSlotLifetime slots, Renderer r, bool retire, RaisedMinionVisualEffect effect = null, GameObject viewRoot = null)
    { using var batch = new LookReleaseBatch(effect, viewRoot); slots.Reconcile(r, retire, batch); }
    internal static void Run(Action<bool,string> check)
    {
        var owners = new RendererLookOwnership<object, LookSlotLifetime>();
        var a = new object(); var b = new object(); var shared = new Material(); var borrowed = new Material(true);
        var r = new Renderer(shared, borrowed); var slots = owners.Claim(1, a, () => new());
        var copy = slots.Read(r, true)[0];
        check(copy != shared && slots.Read(r, true)[0] == copy, "first getter clones a shared slot exactly once");
        slots.Reconcile(r, false); check(!copy.Destroyed && !borrowed.Destroyed, "attached instances stay live");
        var next = new Material(); r.sharedMaterials = new(new[] { next, borrowed });
        var newCopy = slots.Read(r, true)[0]; slots.Reconcile(r, false);
        check(copy.Destroyed && !newCopy.Destroyed && !shared.Destroyed, "equipment change retires detached copy only");
        owners.Claim(1, b, () => throw new Exception("handoff recaptured slots"));
        owners.Release(a, _ => true, s => s.Reconcile(r, true));
        check(r.sharedMaterials[0] == newCopy && !newCopy.Destroyed, "old owner cannot release successor's slots");
        owners.Release(b, _ => true, s => s.Reconcile(r, true));
        check(r.sharedMaterials[0] == next && !next.Destroyed && newCopy.Destroyed && !borrowed.Destroyed && slots.Released == 2, "disable restores current original not stale equipment");
        var last = slots.Read(r, true)[0]; Resources.All.Remove(r); slots.Reconcile(null, true);
        check(last.Destroyed && slots.Released == 3, "renderer destruction still releases owned native objects");
        r = new Renderer(shared); var detached = slots.Read(r, true)[0]; r.sharedMaterials = new(new[] { borrowed });
        slots.Reconcile(r, true); check(detached.Destroyed && r.sharedMaterials[0] == borrowed && !borrowed.Destroyed, "external replacement never overwritten or destroyed");
        r = new Renderer(shared); var adopted = slots.Read(r,true)[0]; var other = new Renderer(adopted);
        var root = new GameObject(other);
        slots.Reconcile(r,true, new RaisedMinionVisualEffect { m_renderers = new[] { r } }, root);
        check(!adopted.Destroyed && other.sharedMaterials[0] == adopted && root.Scans == 1, "a pooled renderer in the same view adopted our copy; do not destroy it");
        r = new Renderer(shared); adopted = slots.Read(r,true)[0]; other = new Renderer(adopted);
        root = new GameObject(); slots.Reconcile(r,true, new RaisedMinionVisualEffect { m_renderers = new[] { other } }, root);
        check(!adopted.Destroyed && root.Scans == 0, "stock renderer adoption needs no hierarchy scan");
        check(Resources.GlobalScans == 0, $"look retirement enumerated global renderers {Resources.GlobalScans} times");
    }
}
