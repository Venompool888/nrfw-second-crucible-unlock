namespace Farming;

// One mailbox per simulation session. A binding is a control interval, not just an entity raw:
// losing control and reacquiring the same entity invalidates its old requests.
internal sealed class FarmCommands
{
    internal sealed class Binding
    {
        internal readonly ulong Hero;
        internal Binding(ulong hero) => Hero = hero;
    }
    private readonly object _lock = new();
    private Binding _binding, _ready;
    private bool _plot, _pack;
    internal Binding Current { get { lock (_lock) return _binding; } }
    internal void Bind(ulong hero)
    {
        lock (_lock)
        {
            if ((_binding?.Hero ?? 0) == hero) return;
            _binding = hero == 0 ? null : new Binding(hero);
            _ready = null;
            _pack = _plot = false;
        }
    }
    internal bool Queue(bool plot)
    {
        lock (_lock)
        {
            if (_ready == null || _ready != _binding) return false;
            if (plot) _plot = true; else _pack = true;
            return true;
        }
    }
    internal (bool Plot, bool Pack) Take(Binding verified)
    {
        lock (_lock)
        {
            _ready = verified == _binding ? verified : null;
            var result = (_ready != null && _plot, _ready != null && _pack);
            _plot = _pack = false;
            return result;
        }
    }
}
