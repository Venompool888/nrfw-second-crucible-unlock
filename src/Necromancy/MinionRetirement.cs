using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppQuantum;

namespace Necromancy;

public sealed partial class NecromancyMod
{
    private static long _lastSweep;
    private static int _sweepLogs;

    private static void SweepMinionState(Frame frame)
    {
        long now = frame.TimeSinceStart.RawValue;
        if (now >= _lastSweep && now - _lastSweep < ResourceLifetime.SweepInterval) return;
        _lastSweep = now;
        var checkedKeys = new Dictionary<ulong, bool>();
        bool Gone(ulong raw)
        {
            if (!checkedKeys.TryGetValue(raw, out bool gone))
            {
                try { gone = !EntityRefExtensions.Has<RaisedMinionComponent>(new EntityRef { Raw = raw }, frame); }
                catch (Exception e) { Error("minion-sweep-probe", e); gone = false; }
                checkedKeys[raw] = gone;
            }
            return gone;
        }
        var keys = new HashSet<ulong>(MinionBirth.Keys);
        keys.UnionWith(Expired); keys.UnionWith(TeamChecked); keys.UnionWith(TeleportMinions);
        keys.UnionWith(PendingMinionProfiles.Keys); keys.UnionWith(MinionProfiles.Keys); keys.UnionWith(MinionLastDamage.Keys);
        keys.UnionWith(BossFollowAnchors.Keys); keys.UnionWith(BossNavIndex.Keys); keys.UnionWith(BossNavMissing);
        keys.UnionWith(BossTargetSuppressed.Keys); keys.UnionWith(BossIdleAnchors.Keys);
        keys.UnionWith(HeldStuck.Keys); keys.UnionWith(HeldHeight); keys.UnionWith(SpacingBase.Keys);
        keys.UnionWith(SpacingRings.Keys); keys.UnionWith(AssistRetarget.Keys); keys.UnionWith(LastReaction.Keys);
        keys.UnionWith(MinionFollowSamples.Keys); keys.UnionWith(SinkSamples.Keys); keys.UnionWith(SinkCorrectionSamples.Keys);
        lock (LastTeleportLog) keys.UnionWith(LastTeleportLog.Keys);
        int retired = 0;
        ResourceLifetime.Sweep(keys, Gone, raw =>
        {
            ++retired;
            MinionBirth.Remove(raw); Expired.Remove(raw); TeamChecked.Remove(raw); TeleportMinions.Remove(raw);
            PendingMinionProfiles.Remove(raw); MinionProfiles.TryRemove(raw, out _); MinionLastDamage.TryRemove(raw, out _);
            BossFollowAnchors.Remove(raw); BossNavIndex.Remove(raw); BossNavMissing.Remove(raw);
            BossTargetSuppressed.Remove(raw); BossIdleAnchors.Remove(raw); HeldStuck.Remove(raw); HeldHeight.Remove(raw);
            SpacingBase.Remove(raw); SpacingRings.Remove(raw); AssistRetarget.Remove(raw); LastReaction.Remove(raw);
            MinionFollowSamples.Remove(raw); SinkSamples.Remove(raw); SinkCorrectionSamples.Remove(raw);
            lock (LastTeleportLog) LastTeleportLog.Remove(raw);
        });
        var owners = new HashSet<ulong>(AssistLast.Keys);
        owners.UnionWith(AssistCombat.Keys); owners.UnionWith(SpacingRoster.Keys);
        foreach (ulong raw in owners)
            if (!EntityRefExtensions.ExistsAndNotPendingDestruction(new EntityRef { Raw = raw }, frame))
            { AssistLast.Remove(raw); AssistCombat.Remove(raw); SpacingRoster.Remove(raw); }
        foreach (var key in ReactionCycle.Keys.Where(k => Gone(k.Minion)).ToArray()) ReactionCycle.Remove(key);
        if (RaisedDamageOwners.Retire(Gone)) Write($"late-hit owner cache retired={RaisedOwnerCache.RetiredLimit} limit={RaisedOwnerCache.RetiredLimit}; oldest retired first");
        // Active visual bindings retire on the Unity thread. Only maintain the fallback roster here if its pump is off.
        if (!_visualsOn || Faults.Off("minion-visuals") || Faults.Off("update"))
            foreach (var pair in Minions) if (Gone(pair.Key)) Minions.TryRemove(pair);
        if (retired > 0 && _sweepLogs++ < 8)
            Write($"minion sweep retired={retired} births={MinionBirth.Count} team={TeamChecked.Count} profiles={MinionProfiles.Count} tracked={TeleportMinions.Count} pending={PendingMinionProfiles.Count}");
    }
}
