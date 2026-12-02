using System;
using System.Collections.Generic;
using Il2CppQuantum;

namespace Necromancy;

public sealed partial class NecromancyMod
{
    private static readonly HashSet<ulong> TeamChecked = new(), Expired = new();
    private static readonly Dictionary<ulong, long> MinionBirth = new();
    private static readonly List<(EntityRef Minion, int Field, long Original)> FollowStartRestore = new();
    private static bool _restoreOff;

    private static void ResetEntityState()
    {
        TeamChecked.Clear(); Expired.Clear(); MinionBirth.Clear(); FollowStartRestore.Clear();
        _restoreOff = false;
    }

    private static void AfterFormationSlot(Frame __0, EntityRef __1, EntityRef __2, ref int __result)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        try
        {
            if (!_enabled || Faults.Off("formation-slot") || __0 == null || !__2.IsValid) return;
            if (SpacingRings.ContainsKey(__2.Raw) && Nrfw.FrameWriteGate.Allows(__0)) __result = 0;
            Minions[__2.Raw] = Environment.TickCount64;
            if (!__0.IsVerified) return;
            RememberRaisedDamageSource(__0, __2);
            if (_lifetimeSeconds > 0 && !MinionBirth.ContainsKey(__2.Raw) && !Expired.Contains(__2.Raw)) MinionBirth[__2.Raw] = __0.TimeSinceStart.RawValue;
            if (!TeamChecked.Contains(__2.Raw) && Nrfw.FrameWriteGate.Allows(__0) && SetMinionTeam(__0, __1, __2)) TeamChecked.Add(__2.Raw);
        }
        catch (Exception e) { Error("formation-slot", e); }
    }

    private static bool BeforeNpcDied(Frame __0, EntityRef __1)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return true;
        try
        {
            if (!_enabled || Faults.Off("npc-died") || !Expired.Contains(__1.Raw) || __0 == null ||
                !EntityRefExtensions.Has<RaisedMinionComponent>(__1, __0)) return true;
            if (__0.IsVerified) Write("expired minion " + __1.Raw + " leaves no corpse");
            return false;
        }
        catch (Exception e) { Error("npc-died", e); return true; }
    }

    private static unsafe void RestoreFollowStartDistances(Frame frame)
    {
        if (Nrfw.ProcessLifetime.IsQuitting) return;
        Exception failure = null;
        for (int i = FollowStartRestore.Count - 1; i >= 0; --i)
        {
            var (minion, field, original) = FollowStartRestore[i];
            try
            {
                if (!EntityRefExtensions.Has<RaisedMinionComponent>(minion, frame)) continue;
                var c = EntityRefExtensions.Get<RaisedMinionComponent>(minion, frame);
                if (c == null) throw new InvalidOperationException("missing component");
                if (field == 1) c->MaxDistanceBeforeTeleport.RawValue = original;
                else if (field == 2) c->EnemySearchRadius.RawValue = original;
                else c->FollowStartDistance.RawValue = original;
            }
            catch (Exception e) { failure ??= new InvalidOperationException($"restore abandoned entity={minion.Raw} field={field} original={original}: {e.Message}", e); }
            finally { FollowStartRestore.RemoveAt(i); }
        }
        if (failure != null) { _restoreOff = true; Error("distance-restore", failure); BreakTeleportHolds(failure); }
    }
}
