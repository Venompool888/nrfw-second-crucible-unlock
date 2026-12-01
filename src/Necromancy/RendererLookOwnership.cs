using System;
using System.Collections.Generic;
using System.Linq;

namespace Necromancy
{
    internal sealed class RendererLookOwnership<TOwner, TOriginal> where TOwner : class
    {
        private readonly Dictionary<int, (TOwner Owner, TOriginal Original)> entries = new();
        internal bool HasOwners => entries.Count != 0;

        internal TOwner OwnerOf(int id) => entries.TryGetValue(id, out var entry) ? entry.Owner : null;

        internal TOriginal Claim(int id, TOwner owner, Func<TOriginal> capture)
        {
            // The first appearance owns the clean baseline. A successor inherits that same snapshot.
            var original = entries.TryGetValue(id, out var entry) ? entry.Original : capture();
            entries[id] = (owner, original);
            return original;
        }

        internal bool MayRemoveNative(int id, TOwner owner)
        {
            var current = OwnerOf(id);
            return current == null || ReferenceEquals(current, owner);
        }

        internal void Release(TOwner owner, Predicate<int> shouldRelease, Action<TOriginal> restore)
        {
            foreach (var pair in entries.Where(p => ReferenceEquals(p.Value.Owner, owner) && shouldRelease(p.Key)).ToArray())
            {
                if (!ReferenceEquals(OwnerOf(pair.Key), owner)) continue;
                restore(pair.Value.Original);
                if (ReferenceEquals(OwnerOf(pair.Key), owner)) entries.Remove(pair.Key);
            }
        }
    }
}
