using System;
using System.Collections.Generic;

namespace Necromancy
{
    internal readonly record struct MinionLookMaterialModel(long Material, long Shader);
    internal readonly record struct MinionLookRendererModel(long Renderer, IReadOnlyList<MinionLookMaterialModel> Materials);

    internal sealed class MinionLookModelTracker
    {
        private Dictionary<long, MinionLookMaterialModel[]> _accepted;

        internal static bool RefreshDue(float refreshSeconds, long now, double nextRefresh) =>
            refreshSeconds > 0 && now >= nextRefresh;

        internal bool ApplyIfNeeded(IReadOnlyList<MinionLookRendererModel> current, bool refreshDue, Func<bool> write)
        {
            if (!refreshDue && !NeedsApply(current)) return false;
            if (!write()) return false;
            Accept(current);
            return true;
        }

        internal bool NeedsApply(IReadOnlyList<MinionLookRendererModel> current)
        {
            if (_accepted == null || _accepted.Count != current.Count) return true;
            foreach (var model in current)
            {
                if (!_accepted.TryGetValue(model.Renderer, out var materials) || materials.Length != model.Materials.Count)
                    return true;
                for (int i = 0; i < materials.Length; ++i)
                    if (materials[i] != model.Materials[i]) return true;
            }
            return false;
        }

        // Advance only after successful appearance writes, so a failed apply remains pending.
        internal void Accept(IReadOnlyList<MinionLookRendererModel> current)
        {
            var accepted = new Dictionary<long, MinionLookMaterialModel[]>(current.Count);
            foreach (var model in current)
            {
                var materials = new MinionLookMaterialModel[model.Materials.Count];
                for (int i = 0; i < materials.Length; ++i) materials[i] = model.Materials[i];
                accepted.Add(model.Renderer, materials);
            }
            _accepted = accepted;
        }
    }
}
