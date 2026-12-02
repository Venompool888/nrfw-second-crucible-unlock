using System.Reflection;

namespace BowgunRepair;

// Both devices use the same owner-checked production route. Resolve the core contract once.
internal static class BlockInputRouting
{
    private static Action<bool> _enable;
    internal static bool Enabled => _enable != null;
    internal static void Install(Type core, Action<string> log)
    {
        var method = core.GetMethod("EnableKeyboard", BindingFlags.Static | BindingFlags.NonPublic,
            null, new[] { typeof(bool) }, null) ?? throw new MissingMethodException("T-105 keyboard route contract");
        _enable = method.CreateDelegate<Action<bool>>();
        _enable(true);
        log("INPUT_EXTENSION_INSTALLED version=0.3.3-combo.20261203-1; shared owner-scoped keyboard/gamepad route");
    }
    internal static void Shutdown() { _enable?.Invoke(false); _enable = null; }
}
