using System;
using System.Threading;
using Il2CppQuantum;

namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        // ---- T-145: "this frame has no raised minion" fast path -------------------------------
        // The regen, friendly-fire and damage hooks run for every entity (or hit) on every simulated frame,
        // predicted ones included. When the frame holds no RaisedMinionComponent at all, each of them returns
        // exactly what its full check would return, so they may skip that check. The answer is read from the
        // frame itself (component iterator), never from the plugin's own minion tables, so every peer takes the
        // same path for the same frame.
        //
        // One answer is kept per (frame object, epoch). The epoch moves on at every point where the minion set of
        // a frame object can change outside the frame's own systems or where a step may end: the end of each
        // simulated frame (EndOfFrameSystem, CorpseMarkerSystem and RaisedMinionSystem postfixes; the last two may
        // be appended after EndOfFrameSystem), every RaisedMinionSpawned event (the only way a frame without
        // minions gains one; a minion spawned by a minion needs one already) and every new world. A frame object
        // that is overwritten by a rollback is preceded by verified frames, whose end-of-frame moves the epoch.
        // Any doubt (gate not armed, read failure) answers "unknown" and the caller runs its full check.

        private sealed class MinionPresence
        {
            internal readonly IntPtr FramePointer;
            internal readonly int Epoch;
            internal readonly bool Any;

            internal MinionPresence(IntPtr frame, int epoch, bool any)
            {
                FramePointer = frame;
                Epoch = epoch;
                Any = any;
            }
        }

        private static MinionPresence _minionPresence;
        private static int _minionPresenceEpoch;
        private static volatile bool _minionPresenceArmed;   // set once the RaisedMinionSpawned postfix is installed
        private static volatile bool _minionPresenceFailed;
        private static int _minionPresenceErrors;

        private static void InvalidateMinionPresence() => Interlocked.Increment(ref _minionPresenceEpoch);

        private static bool FrameHasNoMinions(Frame f) => f != null && FrameHasNoMinions(f.Pointer, f);

        // True only when the frame is known to hold no RaisedMinionComponent. The wrapper is built only on a miss.
        private static bool FrameHasNoMinions(IntPtr frame, Frame wrapper)
        {
            if (!_minionPresenceArmed || _minionPresenceFailed || frame == IntPtr.Zero) return false;
            try
            {
                int epoch = Volatile.Read(ref _minionPresenceEpoch);
                var cached = Volatile.Read(ref _minionPresence);
                if (cached != null && cached.FramePointer == frame && cached.Epoch == epoch) return !cached.Any;
                var f = wrapper ?? new Frame(frame);
                bool any = false;
                foreach (var pair in f.GetComponentIterator<RaisedMinionComponent>())
                {
                    any = true;
                    break;
                }
                Volatile.Write(ref _minionPresence, new MinionPresence(frame, epoch, any));
                return !any;
            }
            catch (Exception e)
            {
                // Local only: from now on every hook runs its full check, which gives the same result.
                _minionPresenceFailed = true;
                if (Interlocked.Increment(ref _minionPresenceErrors) == 1)
                {
                    try { Write("minion presence gate OFF (full checks continue) " + e.GetType().Name + ": " + e.Message); }
                    catch (Exception) { }
                }
                return false;
            }
        }
    }
}
