using System;
using System.Threading;

namespace Nrfw;

internal static class ProcessLifetime
{
    // Each plugin compiles this file into a separate assembly. Share the cell,
    // not a plugin type or delegate; steady-state readers take no lock.
    private const string Key = "NRFW.ProcessLifetime.Quitting.v1";
    private static readonly int[] State = GetProcessState();

    private static int[] GetProcessState()
    {
        lock (string.Intern(Key))
        {
            if (AppDomain.CurrentDomain.GetData(Key) is int[] state) return state;
            state = new int[1];
            AppDomain.CurrentDomain.SetData(Key, state);
            return state;
        }
    }

    internal static bool IsQuitting => Volatile.Read(ref State[0]) != 0;
    internal static void BeginQuit() => Interlocked.Exchange(ref State[0], 1);
}
