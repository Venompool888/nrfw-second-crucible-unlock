using System;
using System.Collections.Generic;
using Il2CppQuantum;
using Events = Il2CppSystem.Collections.Generic.List<Il2CppQuantum.ActionSpawnEntityEvent>;

namespace NRFWExotics;

internal static class HookSpawnRepair
{
    internal static void Apply(TimelineActionData first, TimelineActionData second, Func<long, bool> exists, Action<string> log)
    {
        var plan = new List<(TimelineActionData Timeline, Events Old, Events Next)>();
        foreach (var timeline in new[] { first, second })
        {
            var old = timeline?.SpawnEntityEvents ?? throw new InvalidOperationException("hook spawn events unavailable");
            var kept = new Events();
            for (int i = 0; i < old.Count; i++)
                if (old[i] is { } ev && ev.entityToSpawn.Id.Value != 0 && exists(ev.entityToSpawn.Id.Value)) kept.Add(ev);
            plan.Add((timeline, old, kept.Count == old.Count ? old : kept));
        }
        int tried = 0;
        try
        {
            foreach (var (timeline, old, next) in plan)
            {
                tried++;
                if (old.Pointer != next.Pointer) timeline.SpawnEntityEvents = next;
                if (timeline.SpawnEntityEvents?.Pointer != next.Pointer) throw new InvalidOperationException("hook spawn readback mismatch");
            }
        }
        catch
        {
            while (tried > 0)
            {
                var (timeline, old, next) = plan[--tried];
                try { if (old.Pointer != next.Pointer && timeline.SpawnEntityEvents?.Pointer == next.Pointer) timeline.SpawnEntityEvents = old; }
                catch (Exception e) { log("jawGutter spawn restore FAILED: " + e.Message); }
            }
            throw;
        }
        log($"jawGutter actions sanitized removed={plan[0].Old.Count-plan[0].Next.Count}/{plan[1].Old.Count-plan[1].Next.Count}");
    }
}
