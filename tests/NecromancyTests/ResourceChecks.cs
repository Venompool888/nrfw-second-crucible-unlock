using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using Il2CppQuantum;

namespace Il2CppQuantum { internal class RaiseMinionActionData : AssetObject { internal FP MaxDistanceBeforeTeleport; } }
namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private static readonly Dictionary<ulong,int> BossFollowAnchors = new(), BossNavIndex = new(), BossTargetSuppressed = new(), BossIdleAnchors = new(),
            HeldStuck = new(), SpacingBase = new(), AssistRetarget = new(), LastReaction = new(), MinionFollowSamples = new(), SinkSamples = new(),
            SinkCorrectionSamples = new(), LastTeleportLog = new(), PendingMinionProfiles = new(),
            AssistLast = new(), AssistCombat = new(), SpacingRoster = new();
        private static readonly HashSet<ulong> BossNavMissing = new(), HeldHeight = new(), TeleportMinions = new();
        private static readonly ConcurrentDictionary<ulong,int> MinionProfiles = new(), MinionLastDamage = new();
        private static readonly Dictionary<(ulong Minion,int Rule),int> ReactionCycle = new();
        private static readonly RaisedOwnerCache RaisedDamageOwners = new();
        private static bool _visualsOn = false;

        internal static void ResourceChecks(Action<bool,string> check)
        {
            LookSlotChecks.Run(check);
            var f = new Frame(); var ctx = (IntPtr)123;
            for (ulong i = 3; i < 1003; i++)
            {
                MinionBirth[i] = 12; TeamChecked.Add(i); Expired.Add(i); Minions[i] = 42;
                TeleportMinions.Add(i); BossNavIndex[i] = 1; ReactionCycle[(i, 3)] = 1; HeldHeight.Add(i);
                PendingMinionProfiles[i] = MinionProfiles[i] = MinionLastDamage[i] = 1;
                AssistLast[i] = AssistCombat[i] = SpacingRoster[i] = 1;
                RaisedDamageOwners.Remember((ctx,i), i);
            }
            f.Raised = true; f.TimeSinceStart.RawValue += ResourceLifetime.SweepInterval; SweepMinionState(f);
            check(MinionBirth.Count == 1000 && Expired.Count == 1000 && TeamChecked.Count == 1000, "verified live entries survive without write permission including delayed death markers");
            f.Raised = false; f.TimeSinceStart.RawValue += ResourceLifetime.SweepInterval; SweepMinionState(f);
            check(MinionBirth.Count + TeamChecked.Count + Expired.Count + BossNavIndex.Count + HeldHeight.Count + ReactionCycle.Count == 0, "retired entities reclaimed even with lifetime and write gate off");
            check(AssistLast.Count + AssistCombat.Count + SpacingRoster.Count == 0, "retired owner keys are not minion keys");
            check(TeleportMinions.Count + PendingMinionProfiles.Count + MinionLastDamage.Count + MinionProfiles.Count + Minions.Count == 0, "disabled consumers leave no dead spawn or diagnostic entries");
            int queries = f.Probes; f.TimeSinceStart.RawValue += ResourceLifetime.SweepInterval; SweepMinionState(f);
            check(f.Probes == queries, "next sample does not query historical entities");
            TeamChecked.UnionWith(new ulong[] { 2, 3 }); // fake component 2 throws; it is not proof of retirement
            f.TimeSinceStart.RawValue += ResourceLifetime.SweepInterval; SweepMinionState(f);
            check(TeamChecked.SetEquals(new ulong[] { 2 }), "unknown probe preserves one key without starving other retirements");
            check(!RaisedDamageOwners.Lookup((ctx,3), out _) && RaisedDamageOwners.Lookup((ctx,1002), out var owner) && owner == 1002 && !RaisedDamageOwners.Lookup(((IntPtr)124,1002),out _), "retired FIFO permits recent delayed hit in matching context only");
            RaisedDamageOwners.Clear(); check(!RaisedDamageOwners.Lookup((ctx,1002),out _), "new world discards old owners");
            for (int i = 1; i <= 100; i++)
            {
                var asset = new RaiseMinionActionData { Guid = new() { Value = 12 }, MaxDistanceBeforeTeleport = new() { RawValue = 60 } };
                SelectDistanceContext((IntPtr)i,ctx); TeleportWritten[asset.Pointer] = (asset,12,20,60);
                SelectDistanceContext((IntPtr)i,ctx);
                if (i % 2 == 0) asset.MaxDistanceBeforeTeleport.RawValue = 10;
                SelectDistanceContext((IntPtr)(i+1),ctx);
                check(TeleportWritten.Count == 0 && asset.MaxDistanceBeforeTeleport.RawValue == (i % 2 == 0 ? 10 : 20), "distance journal retirement must match owned write");
            }
            var pending = new SpawnBatch<int,int>(); int limitLogs = 0;
            for (int i = 0; i < 1000; i++) if (pending.Add(i,i,true)) ++limitLogs;
            check(pending.Count == 64 && limitLogs == 1, "entrances cannot bypass batch capacity");
            pending.Allow(false); for (int i = 0; i < 1000; i++) pending.Add(i,i,true);
            pending.Allow(true); pending.Add(1,1,false); pending.Add(7,7,true);
            var batch = pending.Drain(); check(batch.Length == 1 && batch[0].Key == 7 && pending.Count == 0, "blocked events do not replay when grants resume");
            var samples = new HashSet<(ulong,string)>(); int lines = 0;
            for (int i = 0; i < 1000000; i++) if (ResourceLifetime.Sample(samples,((ulong)(i%2 == 0 ? 1 : i),"guard"))) ++lines;
            check(lines == 4 && samples.Count == lines, "mixed unique and repeated no-nav faults have a total key and line budget");
            var failures = new ReadFailureBudget(); int attempts = 0, reports = 0;
            for (int ms = 0; ms < 3600000; ms += failures.DelayMs) { ++attempts; if (failures.Failed()) ++reports; }
            check(reports == 3 && attempts < 70 && failures.DelayMs == 60000, "one hour of locked reads retries with bounded output");
            check(failures.Recover() == attempts && failures.DelayMs == 5000 && failures.Failed(), "recovery resets retry and reporting budget");
        }
    }
}
