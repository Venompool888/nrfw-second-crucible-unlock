using System.Threading;

namespace ExcavationHub
{
    internal enum HubState { Closed, Opening, Open, Faulted, Unloaded }
    internal enum ReleaseReason { Close, Escape, PadCancel, FocusLost, WorldChanged, Fault, Unload }

    internal sealed class HubInputPolicy
    {
        private int _state;
        internal HubState State => (HubState)Volatile.Read(ref _state);
        internal bool OwnsInput => State == HubState.Open;
        internal bool BeginOpen() => Move(HubState.Closed, HubState.Opening);
        internal bool CanvasReady() => Move(HubState.Opening, HubState.Open);
        private bool Move(HubState from, HubState to) => Interlocked.CompareExchange(ref _state, (int)to, (int)from) == (int)from;
        internal void Release(ReleaseReason reason)
        {
            while (true)
            {
                var old = State;
                if (old == HubState.Unloaded) return;
                var next = reason switch {
                    ReleaseReason.Unload => HubState.Unloaded,
                    ReleaseReason.Fault => HubState.Faulted,
                    ReleaseReason.WorldChanged => HubState.Closed,
                    _ => old == HubState.Faulted ? old : HubState.Closed
                };
                if (Move(old, next)) return;
            }
        }
    }
}
