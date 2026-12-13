using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static CrucibleUnlock.FourthKeepersPolicy;

namespace CrucibleUnlock;

internal static partial class FourthKeepersRuntime
{
    private static unsafe void TestCoordinator(Frame f)
    {
        EntityRef owner = new(5), front = new(6);
        var c = new AiCoordinatorComponent { First = front, Second = Ss, Third = Gs, Owner = owner, StaticData = CoordinatorGuid };
        f.FrontAlive = true;
        f.Destroyed = f.Dead = default;
        f.Actions[1] = f.Actions[2] = f.Actions[3] = default;
        f.Hero = new(new(default, default, new(65536)), default);
        f.Keeper = new(default, new(default, default, new(65536)));
        f.TimeSinceStart = new(100 * 65536);
        RouteActive = false;
        Check(BeforeUpdateKeepers(f, &c, out int before) && before == -1 && c.Phase == 0 && f.Disabled.Count == 0,
            "the disabled route never intercepts a coordinator");
        RouteActive = true;
        c.StaticData--;
        Check(BeforeUpdateKeepers(f, &c, out before) && before == -1 && f.Disabled.Count == 0,
            "leave the other coordinator and third trial alone");
        c.StaticData++;
        Check(!BeforeUpdateKeepers(f, &c, out before) && before == -1 && c.Phase == 1 &&
            f.Signals.Phase == 1 && f.Signals.Count == 1 && f.Disabled.SetEquals(new[] { Ss, Gs }),
            "phase one wakes the front and suspends exactly both partners");
        Check(BeforeUpdateKeepers(f, &c, out before) && before == 1 && _phaseTwoStart < 0, "leave the native duel running");
        f.FrontAlive = false;
        Check(BeforeUpdateKeepers(f, &c, out before) && before == 1, "native death transition proceeds");
        c.Phase = 2;
        AfterUpdateKeepers(f, &c, before);
        Check(f.Disabled.Count == 0 && _phaseTwoStart == 100 * 65536 &&
            c.RuntimeData._Keepers.CoordinatedDashTimestamp == f.TimeSinceStart, "wake both native fight states on the transition only");

        var predicted = c;
        f.IsVerified = false;
        f.Dead = Ss;
        Check(!BeforeUpdateKeepers(f, &predicted, out before) && _soloKeeperRaw == 0,
            "a predicted death never steals the verified solo state");
        f.Destroyed = f.Dead = default;
        predicted = c;
        f.Uncontrolled = Gs;
        BeforeUpdateKeepers(f, &predicted, out before);
        Check(_faults == 0 && c.Third == Gs, "a transient prediction cannot disable the whole encounter");
        f.Destroyed = f.Uncontrolled = default;
        f.IsVerified = true;
        f.Actions[2].BlockActionExecution = true;
        Check(!BeforeUpdateKeepers(f, &c, out before) && before == -1 && c.ZoneGuid == BossRoomZoneGuid,
            "blocked dual cast leaves no command and no zone change");
        f.Actions[2] = default;
        int attempts = f.Attempts;
        f.TimeSinceStart = new(103 * 65536);
        Check(BeforeUpdateKeepers(f, &c, out before) && f.Attempts == attempts + 1 && f.Directors[0].InstanceData.ShouldLockVictim,
            "the verified pair can start a throw");
        f.Invincible = Player;
        f.Dead = Ss;
        f.Survivor = Gs;
        Check(!BeforeUpdateKeepers(f, &c, out before) && _soloKeeperRaw == Gs.Raw && !f.Directors[0].InstanceData.ShouldLockVictim &&
            f.Destroyed == owner && c.First == default && c.Second == default && c.Third == default,
            "shield loss releases the coordinator and still honors a dodge");
        Check(!BeforeUpdateKeepers(f, &c, out before) && _soloKeeperRaw == Gs.Raw,
            "a second visit to pending destruction never drops solo state");
        f.Invincible = default;
        f.Actions[1] = default;
        f.TimeSinceStart = new(115 * 65536 - 1);
        Check(TickSoloKeeper(f) && f.Attempts == attempts + 1, "a survivor keeps the paired cooldown until the last tick");
        f.TimeSinceStart = new(115 * 65536);
        Check(TickSoloKeeper(f) && f.Attempts == attempts + 2, "the lone greatsword can open a new grab on cooldown expiry");
        f.Dead = Gs;
        Check(!TickSoloKeeper(f) && _soloKeeperRaw == 0 && _lastGrab == -1 && _phaseTwoStart == -1,
            "the last death clears the next room's cooldowns");
        f.Destroyed = f.Dead = default;
    }
}
