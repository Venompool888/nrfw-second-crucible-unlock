using Il2Cpp;

namespace SandboxTools
{
    // Keep the exact asset that was edited, even if the render pipeline changes before cleanup.
    internal sealed class PhotoFlags
    {
        private readonly MoonRenderPipelineAsset _asset;
        private readonly bool[] _saved;
        private int _owned;
        internal PhotoFlags(MoonRenderPipelineAsset asset)
        {
            _asset = asset;
            _saved = new[]{asset.UIEnabled, asset.DebugUIEnabled, asset.DamageVignetteEnabled,
                asset.WatermarkEnabled, asset.ShowRevision, asset.ShowServerRegion};
        }
        internal void Hide()
        {
            for (int i = 0; i < _saved.Length; i++) if (_saved[i]) { _owned |= 1 << i; Set(i, false); }
        }
        internal void Restore(bool all = false)
        {
            if (all) _owned = (1 << _saved.Length) - 1;
            for (int i = 0; i < _saved.Length; i++) if ((_owned & (1 << i)) != 0)
            { Set(i, _saved[i]); _owned &= ~(1 << i); }
        }
        private void Set(int i, bool value)
        {
            switch (i)
            {
                case 0: _asset.UIEnabled = value; break;
                case 1: _asset.DebugUIEnabled = value; break;
                case 2: _asset.DamageVignetteEnabled = value; break;
                case 3: _asset.WatermarkEnabled = value; break;
                case 4: _asset.ShowRevision = value; break;
                case 5: _asset.ShowServerRegion = value; break;
            }
        }
    }
}
