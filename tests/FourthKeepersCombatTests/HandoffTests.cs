using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static CrucibleUnlock.FourthKeepersPolicy;

namespace CrucibleUnlock;

internal static partial class FourthKeepersRuntime
{
    // Only native transitions are supplied by the fixture. Feed measured
    // root positions at three handoff times through the real mod callbacks.
    private static unsafe void TestHandoff(Frame f)
    {
        static FP Coord(long origin, double metres) => new(origin + (long)Math.Round(metres * 65536));
        static FPVector3 Point(double x, double z) =>
            new(Coord(ArenaCenterXRaw, x), new(3644129), Coord(ArenaCenterZRaw, z));
        var forward = new FPVector3(default, default, new(65536));
        var back = new FPVector3(default, default, new(-65536));
        AiCoordinatorComponent c = new() { Phase = 2, Second = Ss, Third = Gs, Owner = new(4), StaticData = CoordinatorGuid };
        foreach (var (tick, x, z) in new[] { (130, -.17545, 1.56022), (135, -.14169, 1.33976), (141, -.18322, .79415) })
        {
            ResetGrabState();
            f.Actions[1] = f.Actions[2] = f.Actions[3] = default;
            f.Navigate = q => q with { Y = new(3643802) };
            f.Controllers[1].AttackTargetRef = Player;
            f.Keeper = new(Point(0, 0), forward);
            f.Hero = new(Point(.26, 4.094), default);
            f.TimeSinceStart = new(100 * 65536);
            HandlePhaseTwoWake(f, &c);
            f.TimeSinceStart = new(103 * 65536);
            TryGreatSwordGrab(f, Gs, Ss);
            ref var gs = ref f.Directors[0].InstanceData;
            Check(f.Actions[1].ActionLayerData.Id.Value == Frame.Dummy && !gs.ShouldLockVictim,
                "a stationary target at the authored four metre opening is not locked early");

            gs.Time = new(72089);
            f.Keeper = new(Point(.10358, 2.52187), forward);
            UpdateActiveGrabLock(f, Gs, partner: Ss);
            Check(gs.ShouldLockVictim, "the lunge puts the target inside the narrow lock cone");
            gs.VictimLocked = gs.WasVictimLocked = true;
            f.Actions[3].ActionLayerData.Id.Value = Frame.Dummy;
            gs.Time = new(tick * 65536L / 60);
            f.Keeper = new(Point(x, z), forward);
            Check(gs.Time.RawValue >= ReleaseWindowMinRaw && gs.Time.RawValue <= ReleaseWindowMaxRaw &&
                UpdateActiveGrabLock(f, Gs, partner: Ss), "verified handoff point has a landing");

            // Simulate the coordinator writing its one-shot destination and section 5.
            ref var ai = ref f.Controllers[2];
            ref var ssAction = ref f.Actions[2];
            ai.OverrideDestination = Point(x, z + RelayOffsetRaw / 65536d);
            ai.OverrideOrientation = new(default, new(-65536));
            ssAction.ActionLayerData.Id.Value = KeepersBlinkGuid;
            ssAction.CurrentExecutionRequestId.Action = tick;
            ssAction.ActionCtx.StartPosition = Point(-4, 1);
            AfterUpdateKeepers(f, &c, 2);
            var landing = ai.OverrideDestination;
            Check(landing.Y.RawValue == 3644129 && ssAction.ActionCtx.RootMotionScale.X.RawValue == -4096,
                "only the shield steps right into the relay portal");
            long relayStart = gs.Time.RawValue + SectionStart;
            gs.Time = new(relayStart);
            var ssStart = new TransformComponent(landing, back);
            f.Shield = ssStart;
            f.Begin(SwordShieldGrabGuid, Ss, Player);
            ref var ss = ref f.Directors[1].InstanceData;
            AfterUpdateKeepers(f, &c, 2);
            Check(gs.VictimLocked && !ss.ShouldLockVictim, "the new relay cannot inherit the native unconditional lock");
            Check(ai.OverrideDestination == default && ai.OverrideOrientation == default, "handoff consumes the blink order");

            // The original action releases first. The second lock only comes
            // after the shield has moved another 1.1 m towards the thrown player.
            long release = 72089 + 139810;
            long gap = relayStart + 56797 - release;
            Check(gap >= 13107 && gap <= 27525, "opening for an escape lies between 0.20 and 0.42 simulation seconds");
            gs.Time = new(release);
            gs.VictimLocked = false;
            f.Actions[3] = default;
            f.Hero = new(Point(.18742, 9.00093), default);
            ss.Time = new(56797);
            f.Shield = new TransformComponent(new(Coord(landing.X.RawValue, -.15494), landing.Y,
                Coord(landing.Z.RawValue, -1.10414)), back);
            UpdateActiveGrabLock(f, Ss, shield: true);
            Check(ss.ShouldLockVictim, "staying on the throw line permits a real second lock");
            f.Invincible = Player;
            UpdateActiveGrabLock(f, Ss, shield: true);
            Check(!ss.ShouldLockVictim, "rolling on contact escapes a viable relay");
            f.Invincible = default;
            f.Hero = new(Point(3.19, 9.00093), default);
            UpdateActiveGrabLock(f, Ss, shield: true);
            Check(!ss.ShouldLockVictim && !gs.VictimLocked, "a sidestep escapes without re-locking the first grab");
            f.Shield = null;
        }
    }
}
