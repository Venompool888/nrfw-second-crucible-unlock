using Il2CppQuantum;

namespace CrucibleUnlock
{
    internal sealed class FifthWaveProgress
    {
        private long _generation;
        private ulong _spawner, _run;
        private long _runStart;
        private int _mask;
        private bool _done;
        internal void Start(long generation, ulong run = 0, long runStart = 0) { _generation = generation; _run = run; _runStart = runStart; _spawner = 0; _mask = 0; _done = false; }
        internal bool Observe(Frame frame, long generation, EntityRef spawner, int index, bool final)
        {
            if (!frame.IsVerified || generation <= 0 || generation != _generation || _done || !spawner.IsValid ||
                _run == 0 || _run != InfiniteDungeonAPI.StateEntity(frame).Raw || _runStart != InfiniteDungeonAPI.GetRunStartTime(frame).RawValue ||
                index < 0 || index >= FifthTrialPolicy.ExpectedBossCount || final != (index == FifthTrialPolicy.ExpectedBossCount - 1) ||
                (_mask & (1 << index)) != 0 || !frame.Has<IdentityComponent>(spawner) ||
                frame.Get<IdentityComponent>(spawner).Guid != FifthTrialPolicy.WaveSpawnerInstanceGuid ||
                (_spawner != 0 && _spawner != spawner.Raw)) return false;
            if (final && _mask != (1 << index) - 1) return false;
            _spawner = spawner.Raw;
            _mask |= 1 << index;
            if (!final || _mask != (1 << FifthTrialPolicy.ExpectedBossCount) - 1) return false;
            _done = true;
            return !InfiniteDungeonAPI.IsCurrentRoomFinished(frame);
        }
    }
}
