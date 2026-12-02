using System;
using System.Threading;
using Il2CppQuantum;

namespace CrucibleUnlock
{
    internal sealed class TrialSession
    {
        internal readonly long Generation;
        private readonly MoonQuantumGame _game;
        private static TrialSession _current;
        private static long _next;
        private TrialSession(Frame frame) { Generation = Interlocked.Increment(ref _next); _game = frame.Game; }
        internal static TrialSession For(Frame frame)
        {
            var session = Volatile.Read(ref _current);
            return session?._game != null && frame?.Game?.Pointer == session._game.Pointer ? session : null;
        }
        internal static void Install() => TrialRepairLog.Patch(new HarmonyLib.Harmony("NRFW.CrucibleUnlock.Session"),
            typeof(InitializeContentSystem), "OnInit", new[]{typeof(Frame)}, typeof(TrialSession), prefix:nameof(Begin));
        private static void Begin(Frame __0)
        {
            Volatile.Write(ref _current, null);
            try
            {
                BowgunInputRepair.ResetBinding();
                EchoCapRepair.ResetSession();
                EnemyRestorationRuntime.BeginSession();
                ThirdTrialStorageBackend.BeginSession();
                if (__0 != null) Volatile.Write(ref _current, new TrialSession(__0));
            }
            catch (Exception e) { TrialRepairLog.Write("[trial-session] reset failed: " + e.Message); }
        }
    }
}
