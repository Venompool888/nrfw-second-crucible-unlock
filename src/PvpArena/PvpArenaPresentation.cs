using System;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        // T-135: the excavation line has no F-key panels, so the Ctrl+F10 overlay is gone; OnUpdate only drains the log queue.
        public override void OnUpdate()
        {
            try
            {
                if (!_enabled) return;
                FlushLogs();
            }
            catch (Exception ex) { HookFailed(nameof(OnUpdate), ex); }
        }
    }
}
