using System;
using System.Collections.Generic;
using System.Linq;

namespace Necromancy
{
    internal readonly record struct LookMaterialIdentity(int Material, int Shader);

    internal static class LookMaterialRestorePolicy
    {
        internal static bool ShouldRestore<T>(bool written, T current, T lastWritten) =>
            !written || EqualityComparer<T>.Default.Equals(current, lastWritten);
    }

    // A renderer can keep its identity while equipment replaces a material or its shader.
    // Baselines belong to the material generation in one slot, and survive view handoff.
    internal sealed class LookMaterialBaselines<T>
    {
        private readonly Dictionary<(int Slot, int Property), (LookMaterialIdentity Identity, T Value)> _values = new();

        internal T Capture(int slot, int property, LookMaterialIdentity identity, Func<T> capture)
        {
            var key = (slot, property);
            if (!_values.ContainsKey(key)) _values.Add(key, (identity, capture()));
            return _values[key].Value;
        }

        internal void Rebase(IReadOnlyList<LookMaterialIdentity> current, Action<T> restore)
        {
            foreach (var pair in _values.Where(p => p.Key.Slot >= current.Count || current[p.Key.Slot] != p.Value.Identity).ToArray())
            {
                _values.Remove(pair.Key);
                restore(pair.Value.Value);
            }
        }

        internal void Release(Action<T> restore)
        {
            foreach (var entry in _values.Values) restore(entry.Value);
            _values.Clear();
        }
    }
}
