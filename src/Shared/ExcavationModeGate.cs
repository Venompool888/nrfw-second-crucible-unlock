using System;

namespace Nrfw;

internal static class ExcavationModeGate
{
    internal const string StateKey = "NRFW.ExcavationMode.State";

    internal static bool Check(Action<string> log)
    {
        if (AppDomain.CurrentDomain.GetData(StateKey) is "pending" or "ready") return true;
        log?.Invoke("挖掘模式未就绪，本插件停用");
        return false;
    }
}
