using System;

namespace Nrfw;

internal static class ExcavationModeGate
{
    internal const string StateKey = "NRFW.ExcavationMode.State";

    private const string PermissionKey = "NRFW.ExcavationMode.ConfirmedFrame";

    // BCL-only immutable snapshot, shared by the independently compiled plugin assemblies.
    internal static void PublishPermission(string state, bool? offline, bool? store, IntPtr game, IntPtr storage) =>
        AppDomain.CurrentDomain.SetData(PermissionKey, state == "ready" && offline == true && store == true &&
            game != IntPtr.Zero && storage != IntPtr.Zero ? Tuple.Create(game, storage) : null);

    internal static bool IsConfirmedOfflineSession(IntPtr game, IntPtr storage, bool offline) => offline && AppDomain.CurrentDomain.GetData(StateKey) is "ready" &&
        AppDomain.CurrentDomain.GetData(PermissionKey) is Tuple<IntPtr, IntPtr> proof && proof.Item1 == game && proof.Item2 == storage;

    internal static bool Check(Action<string> log)
    {
        if (AppDomain.CurrentDomain.GetData(StateKey) is "pending" or "ready") return true;
        log?.Invoke("挖掘模式未就绪，本插件停用");
        return false;
    }
}
