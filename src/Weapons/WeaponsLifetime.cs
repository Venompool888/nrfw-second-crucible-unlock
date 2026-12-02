using Nrfw;

namespace NRFWWeapons;

public sealed partial class WeaponsMod
{
    public override void OnApplicationQuit()
    {
        ProcessLifetime.BeginQuit();
        _enabled = false;
        Releases.Finish();
        Write("lifetime=process-exit cleanup=managed-only");
        Flush();
    }

    public override void OnDeinitializeMelon()
    {
        _enabled = false;
        if (ProcessLifetime.IsQuitting)
        {
            Releases.Finish();
            FrameWriteGate.RetireStock(Write);
            Flush();
            return;
        }
        ResetSession();
        RetireWeaponViews();
        Releases.Finish();
        _textHooksAttempted = _worldSimSeen = _menuHookSkipLogged = false;
        if (!ProcessLifetime.IsQuitting)
        {
            Write("lifetime=hot-unload cleanup=retire-owned");
            try { _textHarmony?.UnpatchSelf(); } catch { }
            try { _simHarmony?.UnpatchSelf(); } catch { }
        }
        Flush();
    }
}
