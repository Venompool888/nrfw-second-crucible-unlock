using System;
using System.Collections.Generic;
using Il2CppQuantum;
namespace Nrfw { internal static class FrameWriteGate { internal static bool Allows(Frame f) => f.Offline; } }
namespace Necromancy
{
    public sealed partial class NecromancyMod
    {
        private static bool _enabled = true;
        private static readonly RuntimeFaults Faults = new();
        private static readonly Dictionary<ulong,long> SpacingRings = new();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong,long> Minions = new();
        private static int teams, logs, _lifetimeSeconds = 600;
        private static bool teamReady;
        private static void RememberRaisedDamageSource(Frame f, EntityRef e) { }
        private static bool SetMinionTeam(Frame f, EntityRef owner, EntityRef e) { ++teams; return teamReady; }
        private static void Write(string line) => ++logs;
        private static void Error(string site, Exception e) { if (Faults.Fail(site)) Write(site); }
        private static void BreakTeleportHolds(Exception e) => Write("disabled");
        internal static unsafe void Simulate(Action<bool,string> check)
        {
            int result = 3; var entity = new EntityRef { Raw = 1 }; var f = new Frame { Raised = true, Offline = true };
            void Tick() => AfterFormationSlot(f, default, entity, ref result);
            Tick(); teamReady = true; Tick(); Tick();
            check(teams == 2 && MinionBirth.Count == 1, "team commit only after readback");
            Expired.Add(1); check(!BeforeNpcDied(f,entity), "expired minion suppresses marker");
            f.Raised = false; check(BeforeNpcDied(f,entity), "ordinary NPC never suppressed on raw alone");
            ResetEntityState(); f.Raised = true; f.Offline = false; f.TimeSinceStart.RawValue = 77; Tick();
            check(BeforeNpcDied(f,entity) && MinionBirth[1] == 77 && teams == 2, "raw reuse gets new birth; pending gate prevents team write");
            f.Offline = true; Tick(); check(teams == 3, "same raw team initialized in new session");
            ResetEntityState(); _lifetimeSeconds = 0; Tick();
            check(MinionBirth.Count == 0, "disabled lifetime never allocates birth records");
            f.BadVerified = true; int start = f.Reads; logs = 0;
            for (int i = 0; i < 1800; i++) Tick();
            check(f.Reads == start + 5 && logs == 2, "1800 bad verified frames isolated at formation entry");
            var component = new RaisedMinionComponent(); f.Component = (IntPtr)(&component); logs = 0;
            FollowStartRestore.Add((entity,1,23)); FollowStartRestore.Add((new EntityRef { Raw = 2 },0,42));
            for (int i = 0; i < 1800; i++) { RestoreFollowStartDistances(f); RestoreFollowStartDistances(f); }
            check(component.MaxDistanceBeforeTeleport.RawValue == 23 && _restoreOff && logs == 2 && FollowStartRestore.Count == 0, "bad restore quarantined without starving sibling (3600 pumps)");
            FollowStartRestore.Add((entity,1,99)); ResetEntityState(); RestoreFollowStartDistances(f);
            check(!_restoreOff && component.MaxDistanceBeforeTeleport.RawValue == 23, "old pending restore discarded across session");
        }
    }
}
