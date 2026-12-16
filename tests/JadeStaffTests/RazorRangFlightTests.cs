#nullable enable
using System;
using NRFWJadeStaff;
using P = NRFWJadeStaff.JadeStaffPolicy;
using Enemy = NRFWJadeStaff.RazorRangSoftLockCandidate;

internal static class RazorRangFlightTests
{
    private const double Speed = P.RazorRangStraightSpeedMetersPerSec;
    private const double Height = P.RazorRangChestHeightOffsetMeters;

    internal static void Run(Action<bool, string> check)
    {
        TestCastLock(check);
        TestMovingCast(check);
        TestHeldTarget(check);
        TestUpperAcquisition(check);
        var pass = new RazorRangApproach();
        check(!pass.Observe(.4, .3, -.3, -.75) && pass.Observe(.44, .3, .1, .25) &&
            Math.Abs(pass.Time - .43) < 1e-7 && Math.Abs(pass.Horizontal - .3) < 1e-7 && Math.Abs(pass.Vertical) < 1e-7,
            "measure the lateral and vertical offsets at the crossing between simulation ticks");
        var diagonal = new RazorRangApproach();
        check(!diagonal.Observe(.4, 2, 1, 2) && !diagonal.Observe(.45, .5, 1, .5) &&
            diagonal.Observe(.5, -.5, 2, -.5) && diagonal.Horizontal < 1e-7 &&
            Math.Abs(diagonal.Vertical - 1.5) < 1e-7, "distinguish flying high from missing to the side");
        var guide = new RazorRangGuide();
        var near = new Enemy(17, 1.7, 8.5);
        var far = new Enemy(11, 4, 14);
        var behind = new Enemy(12, 0, -1);
        var outside = new Enemy(16, 8, 3);
        var none = Array.Empty<Enemy>();
        check(guide.Begin(false, 0, 0, 0, 1, new[] { far, behind, outside }).EntityRaw == 0,
            "light shot ignores distant and off-axis enemies");
        check(guide.Begin(true, 0, 0, 0, 1, new[] { far, behind, outside }).EntityRaw == far.EntityRaw,
            "follow-up selects an eligible enemy beyond the light cone");
        check(guide.Begin(true, 0, 0, 0, 1, new[] { behind, outside, new Enemy(18, 0, 25) }).EntityRaw == 0,
            "follow-up does not turn backwards or acquire outside its reach");
        guide.Steer(.016, 0, 0, near);
        check(guide.X == 0 && guide.Z == 1 && guide.Target == 0, "empty cast cannot latch on mid-flight");
        var preferred = new Enemy(9, 0, 7, 0);
        foreach (bool second in new[] { false, true })
        {
            check(guide.Begin(second, 0, 0, 1, -.1, new[] { preferred }, preferredHeading: Math.PI / 2) == preferred &&
                guide.Z > .99, "keep native cast target through a right-angle turn during the orbit");
            check(guide.Begin(second, 0, 0, 1, 0, new[] { behind }, preferredHeading: Math.PI / 2).EntityRaw == 0 &&
                guide.X == 1, "no alternate direction when outside both cones");
            check(guide.Begin(second, 0, 0, 1, 0, new[] { preferred with { Z = 25 } },
                preferredHeading: Math.PI / 2).EntityRaw == 0, "cast direction cannot extend soft range");
        }
        check(guide.Begin(false, 0, 0, 0, 1, new[] { far }, true).EntityRaw == far.EntityRaw &&
              Math.Abs(guide.X / guide.Z - far.X / far.Z) < 1e-6, "manual aim takes priority over assist");
        foreach (bool second in new[] { false, true })
        {
            foreach (var locked in new[] { new Enemy(21, -3, -4), new Enemy(22, 24, 18), new Enemy(23, -.06, .08) })
            {
                var acquired = guide.Begin(second, 0, 0, 0, 1, new[] { locked }, true);
                check(acquired == locked && guide.Target == locked.EntityRaw &&
                    Math.Abs(guide.X * locked.Z - guide.Z * locked.X) < 1e-6 &&
                    guide.X * locked.X + guide.Z * locked.Z > 0,
                    $"manual release follows live lock even when facing away, distant or close: second={second} id={locked.EntityRaw}");
            }
            check(guide.Begin(second, 0, 0, 1, 0, new[] { new Enemy(24, 0, 0) }, true).EntityRaw == 0 &&
                  guide.X == 1 && guide.Z == 0, "coincident target has no horizontal direction");
        }
        var symmetric = near with { EntityRaw = 18, X = -near.X };
        check(guide.Begin(true, 0, 0, 0, 1, new[] { near, symmetric }) == near &&
              guide.Begin(true, 0, 0, 0, 1, new[] { symmetric, near }) == near, "ties ignore scan order");
        guide.Begin(true, 0, 0, 0, 1, new[] { near });
        guide.Steer(1.0 / 60, 0, 0, far);
        check(guide.Target == 0 && guide.X == 0, "switching enemy identity releases guidance");
        guide.Begin(true, 0, 0, 0, 1, new[] { near });
        guide.Steer(1.0 / 60, 0, 0, default);
        guide.Steer(1.0 / 60, 0, 0, near);
        check(guide.Target == 0 && guide.X == 0, "dead target or missing entity cannot be reacquired");
        guide.Begin(true, 0, 0, 0, 1, new[] { near });
        guide.Steer(1.0 / 60, 0, 10, near);
        check(guide.Target == 0 && guide.X == 0, "passed target cannot cause a U-turn");
        guide.Begin(true, 0, 0, 0, 1, none);
        check(guide.X == 0 && guide.Z == 1, "no previous heading leaks into an empty throw");
        guide.Begin(true, 0, 0, 0, 1, new[] { near });
        guide.Steer(.016, 0, 6, near with { X = 3.0 });
        check(guide.Target == 0 && guide.X == 0, "a late lateral jump does not postpone the commit distance");
        var early = near with { X = 2.3 };
        guide.Begin(true, 0, 0, 0, 1, new[] { early });
        guide.Steer(.016, 0, 0, early);
        check(guide.Target == early.EntityRaw && guide.X > 0, "fresh shot can follow the post-dodge position");

        foreach (int hz in new[] { 30, 60, 120 })
        {
            double dt = 1.0 / hz;
            var light = new RazorRangGuide();
            var heavy = new RazorRangGuide();
            var moving = new Enemy(3, 1.35, 9);
            light.Begin(false, 0, 0, 0, 1, new[] { moving });
            heavy.Begin(true, 0, 0, 0, 1, new[] { moving });
            double lx = 0, lz = 0, hx = 0, hzPos = 0, maxStep = 0, firstStep = 0;
            double previous = 0, total = 0, minLight = 100, minHeavy = 100;
            bool unit = true;
            for (int i = 0; i < hz * 0.65; ++i)
            {
                var e = moving with { X = moving.X + i * dt * 2.25 };
                light.Steer(dt, lx, lz, e);
                heavy.Steer(dt, hx, hzPos, e);
                double heading = Math.Atan2(heavy.X, heavy.Z) * 180 / Math.PI;
                double delta = Math.Abs(heading - previous);
                if (i == 0) firstStep = delta;
                maxStep = Math.Max(maxStep, delta);
                total += delta;
                previous = heading;
                unit &= Math.Abs(heavy.X * heavy.X + heavy.Z * heavy.Z - 1) < 1e-8;
                if (lz <= e.Z && lz + light.Z * Speed * dt >= e.Z)
                    minLight = Math.Abs(lx + (e.Z - lz) * light.X / light.Z - e.X);
                if (hzPos <= e.Z && hzPos + heavy.Z * Speed * dt >= e.Z)
                    minHeavy = Math.Abs(hx + (e.Z - hzPos) * heavy.X / heavy.Z - e.X);
                lx += light.X * Speed * dt; lz += light.Z * Speed * dt;
                hx += heavy.X * Speed * dt; hzPos += heavy.Z * Speed * dt;
            }
            double lightYaw = Math.Atan2(light.X, light.Z) * 180 / Math.PI;
            check(unit && firstStep < maxStep && maxStep <= 225 * dt + 1e-6 && total <= 52.00001,
                $"smooth turn at {hz}Hz, first={firstStep:F2} peak={maxStep:F2} total={total:F2} unit={unit}");
            check(lightYaw > 1 && lightYaw <= 10.00001 && minLight > minHeavy + 0.25 && minHeavy < 0.5,
                $"follow-up closer to moving target at {hz}Hz, misses {minLight:F3}/{minHeavy:F3}");
            check(heavy.Target == 0 && light.Target == 0, "guidance stops after approach");

            foreach (bool second in new[] { false, true })
            {
                var center = new Enemy(42, 0, 9);
                guide.Begin(second, 0, 0, 0, 1, new[] { center });
                double z = 0;
                while (z < 9 - 2.8)
                {
                    guide.Steer(dt, 0, z, center);
                    z += Speed * dt;
                }
                guide.Steer(dt, 0, z, center);
                check(guide.Target == 0 && guide.X == 0 && z < 9, $"commit before contact {hz}Hz second={second}");
                guide.Steer(dt, 0, z, center with { X = 3, Z = 12 });
                check(guide.Target == 0 && guide.X == 0, "late sidestep escapes without renewed tracking");
                var offset = center with { X = 2.9 };
                guide.Begin(second, 0, 0, 0, 1, new[] { offset });
                double spent = 0, last = 0;
                for (int i = 0; i < hz * 0.6; ++i)
                {
                    guide.Steer(dt, 0, 0, offset with { X = i * dt % .3 < .15 ? 5 : -5 });
                    double angle = Math.Atan2(guide.X, guide.Z) * 180 / Math.PI;
                    spent += Math.Abs(angle - last);
                    last = angle;
                }
                check(spent <= (second ? 52 : 10) + 1e-6 && guide.Z > 0, "zigzag spends absolute turn budget");
            }

            TestSlope(check, dt, x => 0, 0.001, "level");
            TestSlope(check, dt, x => x * 0.48, 0.15, "uphill");
            TestSlope(check, dt, x => -x * 0.48, 0.15, "downhill");
            TestSlope(check, dt, x => 1.8 * Math.Sin(x / 3.4), 0.25, "rolling crest");
            TestSlope(check, dt, x => 0.12 * Math.Floor(x / .7), 0.20, "steps");
            TestSlope(check, dt, x => 2 - 0.5 * Math.Abs(x - 4), 0.38, "sharp ridge");
            TestSlope(check, dt, x => 0.72 * x, 0.20, "steep incline");
            TestSlope(check, dt, x => -0.72 * x, 0.20, "steep decline");
            TestOrbitExit(check, dt);
            TestUpperLevel(check, dt, 9, 4);
            TestUpperLevel(check, dt, 2, 3.5);
            TestUpperLevel(check, dt, 2, 4);
            foreach (double angle in new double[] { 41, -41, 128, 169 })
            {
                TestHeldCurve(check, dt, angle, false);
                TestHeldCurve(check, dt, angle, true);
            }
            TestUpperLevel(check, dt, 1.12, 4);
            TestUpperLevel(check, dt, 1.12, 4, .35);
            TestUpperLevel(check, dt, 9, 4, .5);
            TestUpperLevel(check, dt, 16, 4, .35);
            TestLockedOverhead(check, dt);
            TestOffAxis(check, dt, true, new Enemy(51, 1.5, 2), .10);
            TestOffAxis(check, dt, true, new Enemy(52, -3, 3.1), .32);
            TestOffAxis(check, dt, true, new Enemy(53, 6.5, 7), .40);
            TestOffAxis(check, dt, false, new Enemy(54, 1.3, 2.7), .48);
            TestOffAxis(check, dt, false, new Enemy(55, 3.08, 8.46), .38);
            TestOffAxis(check, dt, false, new Enemy(56, -2.78, 8.56), .38);
            TestLightSteering(check, dt);
            TestGap(check, dt, 12.22, -1.92, 0);
            TestGap(check, dt, 11.02, -1.93, -.82);
            TestGap(check, dt, 8, 1.14, 0);
            TestLowerPlatform(check, dt);
            foreach (bool second in new[] { false, true })
            {
                TestMovingLock(check, dt, second, 12.22, 2.5);
                TestMovingLock(check, dt, second, 16, -2.5);
            }
        }

        foreach (var level in new[] {
            RazorRangAscent.Plan(0, 10, 4, 2), // the ground already follows the line to the target
            RazorRangAscent.Plan(4, 10, 0, 4), // no dive to a lower floor
            RazorRangAscent.Plan(0, 10, .6, 0),
            RazorRangAscent.Plan(0, 10, double.NaN, 0) })
            check(level.OrbitLift(.35) == 0, "a ramp, small bump, gap or lower floor does not initiate a high arc");

        var ground = new RazorRangGround();
        var route = new RazorRangAscent();
        route.Launch(0, Height, 0, new Enemy(81, 0, 12, -2));
        check(route.Grade(.016, 0, Height, 1, .28, true) == .28 && !route.Bridging,
            "a valid surface wins over a lower target under the bridge");
        check(route.Grade(.016, 0, Height, 2, 0, false) < 0 && route.Bridging &&
              route.Grade(.016, 0, Height, 3, -.22, true) == -.22 && !route.Bridging,
            "recover the real slope immediately after missing terrain");
        check(route.Grade(.016, 0, Height, 11, 0, false) == 0 && !route.Bridging,
            "do not dive into a lower level if a solid floor ends too late");
        route.Launch(0, Height, 0, default);
        check(route.Grade(.016, 0, Height, 0, 0, false) == 0 && !route.Bridging, "no height plan on an empty cast");
        check(ground.Follow(.016, Height, .6, 0, .2, .4) > 0, "anticipates rising ground ahead");
        check(ground.Follow(.016, Height, .6, 0, double.NaN, .4) == 0, "no floor holds height");
        check(ground.Follow(.016, Height, .6, 0, -3, -3) == 0, "no diving at a cliff");
        check(ground.Follow(.016, Height, .6, 0, 2, 2) == 0, "no climbing walls");
        check(ground.Follow(.016, Height, .6, -4, -4, -4) == 0, "no switch to the layer below a bridge");
        check(ground.Follow(.016, Height, .6, 0, 0, 4) == 0, "invalid preview does not drag the path onto a ledge");
        check(ground.Follow(.016, Height, .6, double.NaN, 0, 0) == 0, "missing centre height is safe");
        check(!ground.HasSurface && ground.Follow(.016, Height, .6, 0, .14, .28) > 0 && ground.HasSurface,
            "sampling resumes on the original level after a gap");
        foreach (int sign in new[] { -1, 1 })
        {
            var missed = new RazorRangGround();
            missed.Follow(.016, Height, .6, 0, .2 * sign, .4 * sign);
            missed.Follow(.016, Height, .6, double.NaN, double.NaN, double.NaN);
            double recovered = missed.Follow(.016, Height, .6, .65 * sign, .82 * sign, .99 * sign);
            check(missed.HasSurface && recovered * sign > .1,
                $"resume a continuous ramp after a missed probe, direction={sign}");
            check(missed.Follow(.016, Height, .6, .65 * sign, .65 * sign, double.NaN) == 0,
                "do not capture an unconfirmed shelf when far from nominal clearance");
        }
        check(RazorRangGround.OrbitLift(.35, double.NaN) == 0 &&
              RazorRangGround.OrbitLift(.35, 2) == 0 &&
              RazorRangGround.OrbitLift(.10, .3) == 0, "orbit ignores cliffs, missing data and early samples");
    }

    private static void TestLightSteering(Action<bool, string> check, double dt)
    {
        var guide = new RazorRangGuide();
        var offset = new Enemy(57, 3.08, 8.46);
        guide.Begin(false, 0, 0, 0, 1, new[] { offset });
        double yaw = Math.Atan2(guide.X, guide.Z), spent = 0;
        for (double t = 0; t < .24; t += dt)
        {
            guide.Steer(dt, 0, 0, offset with { X = offset.X + .12 * Math.Sin(30 * t) });
            double next = Math.Atan2(guide.X, guide.Z);
            spent += Math.Abs(next - yaw);
            yaw = next;
        }
        check(spent > .05 && spent <= Math.PI / 18 + 1e-6 && guide.Target == 0,
            "initial correction leaves a limited light arc under continuous movement");
        guide.Begin(false, 0, 0, 0, 1, new[] { offset }, true);
        guide.Steer(dt, 0, 0, offset);
        double heading = guide.X;
        guide.Steer(dt, 0, 0, offset with { X = offset.X + dt * 12 });
        check(guide.Target == 0 && guide.X == heading, "a sharp lateral dash breaks the light arc");
    }

    private static void TestMovingLock(Action<bool, string> check, double dt, bool second, double range, double strafe)
    {
        var guide = new RazorRangGuide();
        var enemy = new Enemy(31, 0, range, 0);
        guide.Begin(second, 0, 0, 1, 0, new[] { enemy }, true);
        double x = 0, z = 0, error = double.NaN;
        for (double t = 0; t < .65; t += dt)
        {
            guide.Steer(dt, x, z, enemy with { X = t * strafe });
            if (z < range && z + guide.Z * Speed * dt >= range)
            {
                double until = (range - z) / (guide.Z * Speed);
                error = Math.Abs(x + guide.X * Speed * until - (t + until) * strafe);
            }
            x += guide.X * Speed * dt;
            z += guide.Z * Speed * dt;
        }
        check(error < (second ? .22 : .35) && guide.Target == 0,
            $"manual strafe {1 / dt:F0}Hz second={second} range={range} miss={error:F3}");
    }

    private static void TestMovingCast(Action<bool, string> check)
    {
        // A live enemy straight ahead at preview is off-axis after a strafe.
        // The player may also move the exit backwards across the light search boundary.
        foreach (bool second in new[] { false, true })
        {
            var guide = new RazorRangGuide();
            var enemy = new Enemy(81, 0, 9, 0);
            var preview = guide.Begin(second, 0, 0, 0, 1, new[] { enemy }, groundY: 0);
            check(preview == enemy, "level target is available at half orbit");
            var intent = new RazorRangIntent { Preview = preview.EntityRaw };
            intent.Observe(0, 82, moving: true);
            var live = enemy with { X = .5 };
            var picked = guide.BeginSelected(second, 1.5, 0, 0, 1, 0, intent, new[] { live }, out _);
            check(picked == live && guide.Z > .98 && guide.X < -.08,
                $"strafe retains the preview and aims from the real exit at the live enemy, second={second}");
            picked = guide.BeginSelected(second, 0, 0, -1, 0, 1, intent, new[] { enemy }, out _);
            check(picked == enemy, $"backpedalling keeps a previously chosen enemy, second={second}");
        }
        // A moving caster has a native suggestion at 12 m but faces across the enemy.
        var native = new Enemy(77, 0, 12, 0);
        var flight = new RazorRangGuide();
        var cast = new RazorRangCast();
        cast.Observe(10, false, 12, 100, 0, 77, moving: true);
        cast.Observe(11, false, 12, 110, 0, 82);
        var moving = cast.Capture(12, false, 12, 120);
        foreach (bool second in new[] { false, true })
            check(flight.BeginSelected(second, 0, 0, 0, 1, 0, moving, new[] { native }, out _) == native && flight.Z > .99,
                $"movement direction does not veto the native aim, second={second}");

        check(moving.Preferred == 82 && moving.Selected == 77 && moving.Manual == 0,
            "remember the first native choice separately from later suggestions and explicit locks");
        foreach (bool second in new[] { false, true })
        {
            var replacement = native with { EntityRaw = 82 };
            var lost = moving;
            lost.Preview = 77;
            var missing = flight.BeginSelected(second, 0, 0, 0, 1, 0, lost, Array.Empty<Enemy>(), out _);
            var picked = flight.BeginSelected(second, 0, 0, 0, 1, 0, lost, new[] { replacement }, out _, afterLoss: true);
            check(missing.EntityRaw == 0 && picked == replacement && flight.Z > .99,
                $"a dead preview does not block the new native suggestion while strafing, second={second}");
            foreach (var other in new[] { native, replacement with { EntityRaw = 83 }, replacement with { Z = 23 } })
                check(flight.BeginSelected(second, 0, 0, 0, 1, 0, lost, new[] { other }, out _, afterLoss: true).EntityRaw == 0,
                    "only the latest reachable native suggestion is eligible after loss");
        }
        var predicted = moving;
        predicted.Preview = 82;
        check(predicted.Selected == 82 && moving.Selected == 77, "predicted preview cannot publish a target");
        cast.FollowUpQueued = true;
        cast.Observe(12, true, 13, 0, 0, 82);
        var follow = cast.Capture(13, true, 13, 10);
        check(follow.Selected == 77 && follow.Preview == 0,
            "a queued second throw can use the initial native choice if the first could not publish");
        follow.Pair?.Publish(501, 81);
        var first = new Enemy(81, 0, -8, 0);
        check(follow.ResolveLock(true, 0, 0, 0, default, first, out _) == first &&
              follow.ResolveLock(true, 0, 0, 0, native, first, out _) == native,
            "live first throw takes precedence over movement, and manual selection takes precedence over both");
        cast.Observe(13, false, 14, 0, 0, 77);
        var idle = cast.Capture(14, false, 14, 10);
        check(idle.Selected == 0 && !idle.MoveInput &&
              flight.Begin(false, 0, 0, 0, 1, new[] { native }, groundY: 0).EntityRaw == 0,
            "a later standing throw does not inherit motion or the extended retention distance");
        idle.Observe(0, 0, moving: true);
        check(idle.Selected == 77, "starting movement during orbit preserves the native choice from windup");
        cast.Observe(14, false, 14, 10, 0, 88, moving: true);
        cast.Observe(15, false, 14, 1, 0, 0);
        check(cast.Capture(16, false, 14, 11).Selected == 0, "a rewound cast cannot borrow future movement");
        foreach (var bad in new[] { default, native with { EntityRaw = 82 }, native with { Z = 22.1 },
            native with { Z = 22, Y = 14 }, native with { Z = 0 }, native with { Z = 1, Y = -4 },
            native with { Z = 1, Y = 9 }, native with { X = double.NaN } })
            check(flight.BeginSelected(false, 0, 0, 0, 0, 1, moving, new[] { native }, out _) == native &&
                  flight.BeginSelected(false, 0, 0, 0, 0, 1, moving, new[] { bad }, out _).EntityRaw == 0 &&
                  flight.Target == 0, $"only a matching, reachable enemy may survive movement: {bad}");
        check(flight.Begin(false, 0, 0, 0, -1, new[] { native }, groundY: 0).EntityRaw == 0 &&
              flight.Begin(true, 0, 0, 0, -1, new[] { native }, groundY: 0).EntityRaw == 0,
            "movement retention cannot open a new scan behind the player");
        foreach (int hz in new[] { 30, 60, 120 })
        foreach (bool second in new[] { false, true })
        foreach (bool dodge in new[] { false, true })
            TestMovingRelease(check, moving, hz, second, dodge);
    }

    private static void TestMovingRelease(Action<bool, string> check, RazorRangIntent moving, int hz, bool second, bool dodge)
    {
        // Same selected enemy, rotating movement direction. Measure the whole
        // approach, including headings just inside either acquisition cone.
        var enemy = new Enemy(77, 0, 8, 0);
        double dt = 1.0 / hz;
        double min = double.PositiveInfinity, max = 0;
        int passed = 0;
        for (int degrees = -175; degrees <= 180; degrees += 5)
        {
            double angle = degrees * Math.PI / 180;
            var guide = new RazorRangGuide();
            var picked = guide.BeginSelected(second, 0, 0, 0, Math.Sin(angle), Math.Cos(angle), moving, new[] { enemy }, out _);
            double x = 0, z = 0;
            var pass = new RazorRangApproach();
            for (double t = 0; t < .65; t += dt)
            {
                var live = dodge && z >= 5.2 ? enemy with { X = 2 } : enemy;
                guide.Steer(dt, x, z, live);
                if (pass.Observe(t, x - live.X, 0, z - live.Z, guide.X, guide.Z))
                {
                    if (picked == enemy && guide.Target == 0) ++passed;
                    min = Math.Min(min, pass.Horizontal);
                    max = Math.Max(max, pass.Horizontal);
                    break;
                }
                x += guide.X * dt * Speed;
                z += guide.Z * dt * Speed;
            }
        }
        check(passed == 72 && (dodge ? min > 1.5 && max < 2.5 : max < .35),
            $"moving cast approach at {hz}Hz second={second} dodge={dodge} passed={passed} miss={min:F3}..{max:F3}");
    }

    private static void TestHeldTarget(Action<bool, string> check)
    {
        // The hold branches at frame 25, well before the first release at frame 40.
        var cast = new RazorRangCast();
        cast.Observe(19, false, 12, 190, 0, 81);
        var first = cast.Capture(20, false, 12, 200);
        cast.FollowUpQueued = true;
        cast.Observe(20, true, 13, 0, 0, 81);
        cast.Observe(21, true, 13, 10, 0, 82);
        var guide = new RazorRangGuide();
        var enemy = new Enemy(81, 0, 8, 0);
        var chosen = guide.Begin(false, 0, 0, 0, 1, new[] { enemy });
        first.Pair?.Publish(43, chosen.EntityRaw);
        var second = cast.Capture(22, true, 13, 20);
        check(chosen == enemy && first.Preferred == enemy.EntityRaw && second.Preferred == 82,
            "a new soft suggestion can arrive while the first is circling");
        foreach (int degrees in new[] { 169, 128, 41 })
        {
            double angle = degrees * Math.PI / 180;
            double x = Math.Sin(angle), z = Math.Cos(angle);
            var other = new Enemy(82, x * 6, z * 6, 0);
            var locked = second.ResolveLock(true, 0, 0, 0, default, chosen, out var chain);
            var picked = locked.EntityRaw != 0
                ? guide.Begin(true, 0, 0, x, z, new[] { locked }, inherited: true)
                : guide.Begin(true, 0, 0, x, z, new[] { other, chosen });
            check(picked == enemy && guide.Target == enemy.EntityRaw && guide.Z > .85,
                $"a held second throw stays on the first enemy after a {degrees} degree turn, got {picked.EntityRaw}");
            check(chain == "kept" && second.Pair?.Projectile == 43, "the held throw records its actual predecessor");
        }
        var changed = new Enemy(83, 2, 3, 0);
        var moved = enemy with { X = 3, Z = -7, Y = 4 };
        check(second.ResolveLock(true, 0, 0, 0, changed, moved, out _) == changed,
            "manual retarget overrides inheritance");
        check(second.ResolveLock(true, 0, 0, 0, default, moved, out _) == moved,
            "use the live enemy position after a dodge and a floor change");
        var farLedge = enemy with { Z = 21.9, Y = 4 };
        check(second.ResolveLock(true, 0, 0, 0, default, farLedge, out _) == farLedge &&
              second.ResolveLock(true, 0, 0, 0, default, farLedge with { Y = 15 }, out _).EntityRaw == 0,
            "retain a reachable target within horizontal range without exceeding the flight lifetime");
        check(second.ResolveLock(true, 0, 0, 0, default, default, out _).EntityRaw == 0 &&
              second.ResolveLock(true, 0, 0, 0, default, changed, out _).EntityRaw == 0 &&
              second.ResolveLock(true, 0, 0, 0, default, moved with { Z = 22 }, out _).EntityRaw == 0 &&
              second.ResolveLock(false, 0, 0, 0, default, moved, out _).EntityRaw == 0,
            "only the real, live and reachable predecessor target is inherited by a second blade");
        cast.Observe(22, false, 14, 0, 0, 81);
        var next = cast.Capture(23, false, 14, 10);
        first.Pair?.Publish(43, 99);
        check(next.Pair?.Target == 0, "late release from an old throw cannot redirect a new cast");
        cast.Observe(23, true, 15, 0, 0, 0);
        next.Pair?.Publish(44, 100);
        check(cast.Capture(24, true, 15, 10).Pair == null, "an unqueued second action cannot inherit");
        second.Pair?.Rewind(44);
        check(second.Pair?.Target == 99, "another projectile cannot invalidate this release");
        first.Pair?.Rewind(43);
        check(second.Pair?.Target == 0, "rewinding the first throw clears the released target");
    }

    private static void TestHeldCurve(Action<bool, string> check, double dt, double angle, bool dodge)
    {
        var cast = new RazorRangCast();
        cast.Observe(19, false, 1, 10, 0, 42);
        var first = cast.Capture(20, false, 1, 20);
        cast.FollowUpQueued = true;
        cast.Observe(20, true, 2, 0, 0, 57);
        var second = cast.Capture(21, true, 2, 10);
        // The first scan chose neither controller suggestion. Even a copy
        // taken before the first release must see that confirmed choice.
        var enemy = new Enemy(99, 0, 8, 0);
        first.Pair?.Publish(100, 99);
        var target = second.ResolveLock(true, 0, 0, 0, default, enemy, out _);
        var guide = new RazorRangGuide();
        double rad = angle * Math.PI / 180;
        var chosen = guide.Begin(true, 0, 0, Math.Sin(rad), Math.Cos(rad), new[] { target }, inherited: true);
        double x = 0, z = 0, yaw = Math.Atan2(guide.X, guide.Z), initial = Math.Abs(yaw);
        double peak = 0, travel = 0;
        var pass = new RazorRangApproach();
        bool passed = false;
        for (double t = 0; t < .65; t += dt)
        {
            var live = dodge && z >= 5.2 ? enemy with { X = 2.0 } : enemy;
            guide.Steer(dt, x, z, live);
            if (pass.Observe(t, x - live.X, 0, z - live.Z, guide.X, guide.Z)) { passed = true; break; }
            double next = Math.Atan2(guide.X, guide.Z);
            peak = Math.Max(peak, Math.Abs(next - yaw));
            travel += Math.Abs(next - yaw);
            yaw = next;
            x += dt * Speed * guide.X;
            z += dt * Speed * guide.Z;
        }
        string context = $"facing={angle} hz={1/dt:F0} dodge={dodge} offset={pass.Horizontal:F3}";
        check(chosen == enemy && passed && guide.Target == 0 &&
            (dodge ? pass.Horizontal > 1.5 && pass.Horizontal < 2.3 : pass.Horizontal < .25),
            "held blade reaches the actual first target and permits a late dodge " + context);
        check(initial < .20 && travel < .30 && peak <= dt * 225 * Math.PI / 180 + 1e-7 &&
            (Math.Abs(angle) > 45 || travel > .02), "held blade bends smoothly without initially flying away " + context);
    }

    private static void TestUpperAcquisition(Action<bool, string> check)
    {
        // The player stands 3.12 metres away. After circling, only two metres
        // of horizontal travel remain to the front edge of the upper platform.
        var high = new Enemy(91, 0, 3.12, 4);
        foreach (bool second in new[] { false, true })
        {
            var guide = new RazorRangGuide();
            var picked = guide.Begin(second, 0, 1.12, 0, 1, new[] { high }, groundY: 0);
            var ascent = RazorRangAscent.Plan(0, 3.12, picked.Y, 0);
            check(picked == high && ascent.OrbitLift(.175) == 0 && ascent.OrbitLift(.26) > 0,
                $"acquire the forward ledge above before the end of the orbit, second={second}");
            var regular = new Enemy(92, .5, 4, .25);
            check(guide.Begin(second, 0, 1.12, 0, 1, new[] { regular, high }, groundY: 0) == regular &&
                  guide.Begin(second, 0, 1.12, 0, 1, new[] { high, regular }, groundY: 0) == regular,
                "a steep ledge cannot steal an existing front target in either scan order");
            foreach (var reject in new[] { high with { Y = -4 }, high with { Y = 10 }, high with { Y = double.NaN },
                high with { Z = 1.42 }, high with { Z = 0 }, high with { X = 3 } })
                check(guide.Begin(second, 0, 1.12, 0, 1, new[] { reject }, groundY: 0).EntityRaw == 0,
                    $"ignore unreachable, low or off-axis ledge {reject}");
            check(guide.Begin(second, 0, 1.12, 1, 0, new[] { high }, preferredHeading: Math.PI / 2,
                    groundY: 0) == high &&
                  guide.Begin(second, 0, 1.12, 1, 0, new[] { high with { Y = -4 } },
                    preferredHeading: Math.PI / 2, groundY: 0).EntityRaw == 0,
                "the original cone can retain the ledge but cannot bypass height rejection");
        }
    }

    private static void TestCastLock(Action<bool, string> check)
    {
        var cast = new RazorRangCast();
        cast.Observe(10, false, 5, 100, 17, 45);
        cast.Observe(11, false, 5, 110, 0, 45);
        var first = cast.Capture(12, false, 5, 120);
        first.Observe(0, 22);
        check(first.Manual == 17, "missing controller lock at spawn or exit must not redirect a manual cast");
        check(cast.Capture(12, true, 5, 120).Manual == 0 &&
              cast.Capture(12, false, 6, 120).Manual == 0 &&
              cast.Capture(12, false, 5, 90).Manual == 0 &&
              cast.Capture(20, false, 5, 120).Manual == 0, "ignore stale or mismatched action when copying into flight");
        cast.FollowUpQueued = true;
        cast.Observe(12, true, 6, 0, 0, 0);
        var second = cast.Capture(13, true, 6, 10);
        check(second.Manual == 17, "held follow-up keeps the first lock across action replacement");
        second.Observe(32, 0);
        second.Observe(0, 45);
        check(second.Manual == 32 && first.Manual == 17, "explicit retarget is local to each orbit");
        cast.Observe(13, false, 7, 0, 0, 0);
        check(cast.Capture(14, false, 7, 10).Manual == 0, "new first cast must start empty");
        cast.Observe(14, false, 7, 10, 28, 0);
        cast.Observe(15, true, 8, 0, 0, 0);
        check(cast.Capture(16, true, 8, 20).Manual == 0, "unrelated follow-up cannot borrow a previous cast");
        cast.Observe(16, false, 9, 0, 0, 43);
        cast.Observe(17, false, 9, 10, 0, 0);
        var soft = cast.Capture(18, false, 9, 20);
        check(soft.Preferred == 43 && soft.Manual == 0, "native assist survives an empty read without becoming a hard lock");
        cast.Observe(18, false, 9, 2, 0, 0);
        check(cast.Capture(19, false, 9, 10).Preferred == 0, "action rewind forgets future choices");
    }

    private static void TestOffAxis(Action<bool, string> check, double dt, bool second, Enemy enemy, double tolerance)
    {
        var guide = new RazorRangGuide();
        var picked = guide.Begin(second, 0, 0, 0, 1, new[] { enemy });
        double x = 0, z = 0, closest = double.PositiveInfinity;
        for (double t = 0; t < .65; t += dt)
        {
            guide.Steer(dt, x, z, enemy);
            double step = Speed * dt;
            double along = Math.Clamp((enemy.X - x) * guide.X + (enemy.Z - z) * guide.Z, 0, step);
            double dx = enemy.X - x - along * guide.X, dz = enemy.Z - z - along * guide.Z;
            closest = Math.Min(closest, Math.Sqrt(dx * dx + dz * dz));
            x += step * guide.X;
            z += step * guide.Z;
        }
        check(picked == enemy && closest < tolerance,
            $"side target in cone at {1 / dt:F0}Hz second={second} id={enemy.EntityRaw}, lateral miss={closest:F3}");
    }

    private static void TestLowerPlatform(Action<bool, string> check, double dt)
    {
        // A locked enemy across an open gap. The controller goes blank,
        // guidance commits, and a real lower platform returns near the enemy.
        var intent = new RazorRangIntent();
        intent.Observe(74, 0);
        intent.Observe(0, 0);
        var enemy = new Enemy(74, -4.73, 11.27, -1.92);
        var guide = new RazorRangGuide();
        var picked = guide.Begin(false, 0, 0, 1, 0, new[] { enemy }, intent.Manual == enemy.EntityRaw);
        var ground = new RazorRangGround();
        var arc = new RazorRangAscent();
        var pass = new RazorRangApproach();
        arc.Launch(0, Height, 0, picked);
        double x = 0, z = 0, y = Height, probe = RazorRangGround.ProbeSpacing(dt);
        bool bridged = false, recovered = false, passed = false;
        for (double t = 0; t < .65; t += dt)
        {
            if (pass.Observe(t, x - enemy.X, y - enemy.Y - Height, z - enemy.Z)) { passed = true; break; }
            guide.Steer(dt, x, z, guide.Target == 0 ? default : enemy);
            double floor = z < 2 ? -7.18 : z < 8 ? double.NaN : -1.92;
            double slope = ground.Follow(dt, y, probe, floor, floor, floor);
            double grade = arc.Grade(dt, x, y, z, slope, ground.HasSurface);
            bridged |= arc.Bridging;
            recovered |= ground.HasSurface && !arc.Bridging && z >= 8;
            double step = Speed * dt / Math.Sqrt(1 + grade * grade);
            x += step * guide.X;
            z += step * guide.Z;
            y += step * grade;
        }
        check(bridged && recovered && passed && guide.Target == 0 && pass.Horizontal < .02 && Math.Abs(pass.Vertical) < .12,
            $"locked lower platform at {1 / dt:F0}Hz lateral={pass.Horizontal:F3} height={pass.Vertical:F3}");
    }

    private static void TestGap(Action<bool, string> check, double dt, double range, double rise, double lift)
    {
        // A lower ledge with no reliable collision samples between caster and enemy.
        // Measure the actual swept segment, including the part after steering commits.
        var enemy = new Enemy(92, 0, range, rise);
        var arc = RazorRangAscent.Plan(0, range, rise, double.NaN);
        double z = 0, y = Height + lift, atTarget = double.NaN;
        arc.Launch(0, y, 0, enemy);
        double last = 0, biggestTurn = 0;
        for (double t = 0; t < .65; t += dt)
        {
            double grade = arc.Grade(dt, 0, y, z, 0);
            double step = Speed * dt / Math.Sqrt(1 + grade * grade);
            if (z < range && z + step >= range) atTarget = y + (range - z) * grade;
            biggestTurn = Math.Max(biggestTurn, Math.Abs(grade - last));
            y += step * grade;
            z += step;
            last = grade;
        }
        check(Math.Abs(atTarget - (rise + Height)) < .12 && biggestTurn < .21 && last == 0,
            $"bridge gap at {1 / dt:F0}Hz range={range:F2} vertical miss={atTarget - rise - Height:F3} peak={biggestTurn:F3}");
    }

    private static void TestLockedOverhead(Action<bool, string> check, double dt)
    {
        // Enemy directly above the owner. The orbit puts the blade in front
        // of the player, so its initial horizontal bearing must point back.
        var high = new Enemy(100, 0, 0, 4);
        var arc = RazorRangAscent.Plan(0, 0, 4, double.NaN);
        double x = 0, z = .42, y = Height;
        bool bounded = true;
        for (int i = 0; i * dt < .35; ++i)
        {
            double lift = arc.OrbitLift((i + 1) * dt);
            var orbit = P.ComputeRazorRangFlightStep(i * dt, dt, .35, 1.12, Height + lift, 38, 1,
                Math.PI / 2, false, x, y, z, 0, 0, 0, 0, 1);
            x += orbit.VelocityX * dt;
            y += orbit.VelocityY * dt;
            z += orbit.VelocityZ * dt;
            bounded &= orbit.VelocityY >= -1e-5 && orbit.VelocityY <= 22;
        }
        var guide = new RazorRangGuide();
        var picked = guide.Begin(true, x, z, 0, 1, new[] { high }, true);
        check(!high.WithinAutoHeight(x, 0, z) && picked == high && guide.Z < -.99 && bounded &&
            y > 2 && y < 3, $"manual overhead takes priority and lifts through orbit at {1 / dt:F0}Hz");
        arc.Launch(x, y, z, picked);
        guide.Steer(dt, x, z, picked);
        double grade = arc.Grade(dt, x, y, z, 0);
        check(guide.Target == 0 && grade > 0 && guide.Z < -.99,
            "close horizontal commit preserves the upward leg without steering after a dodge");
    }

    private static void TestUpperLevel(Action<bool, string> check, double dt, double range, double rise, double lip = .8)
    {
        var high = new Enemy(92, 0, range, rise);
        var arc = RazorRangAscent.Plan(0, range + 1.12, rise, 0);
        double early = arc.OrbitLift(.21), lift = arc.OrbitLift(.35);
        check(arc.OrbitLift(.175) == 0 && early > 0 && early < lift * .25 && lift < rise,
            $"upper floor starts smoothly after half orbit, range={range} lift={lift:F2}");
        double z = 0, y = Height + lift, last = 0, atTarget = double.NaN;
        arc.Launch(0, y, 0, high, lip);
        bool smooth = true;
        double clearance = double.NaN;
        for (double t = 0; t < .65; t += dt)
        {
            // Lower floor, a missing projection, then the upper ledge.
            double floor = z < .5 * lip * range ? 0 : z < lip * range ? double.NaN : rise;
            double grade = arc.Grade(dt, 0, y, z, floor == 0 ? -.25 : 0);
            double dz = Speed * dt / Math.Sqrt(1 + grade * grade);
            if (z < lip * range && z + dz >= lip * range) clearance = y + (lip * range - z) * grade - rise;
            if (z < range && z + dz >= range) atTarget = y + (range - z) * grade;
            smooth &= double.IsFinite(grade) && grade >= -1e-5 && grade <= 4.001;
            if (z >= lip * range && z <= range) smooth &= y > rise + .15;
            y += grade * dz;
            z += dz;
            last = grade;
        }
        check(smooth && Math.Abs(atTarget - rise - Height) < .27 && last == 0,
            $"upper platform at {1 / dt:F0}Hz range={range}, arrival={atTarget:F2} target={rise + Height:F2}");
        check(clearance > .15, $"clear the lip at {1 / dt:F0}Hz, range={range}, edge={lip} clearance={clearance:F2}");
    }

    private static void TestOrbitExit(Action<bool, string> check, double dt)
    {
        foreach (double slope in new[] { -0.55, 0.55 })
        {
            double x = 0, z = P.RazorRangSpawnForwardOffsetMeters, y = Height;
            double maxSpeed = 0;
            for (int i = 0; i * dt < P.RazorRangOrbitDurationSeconds; ++i)
            {
                var offset = P.OrbitOffset((i + 1) * dt, P.RazorRangOrbitDurationSeconds, P.RazorRangOrbitRadiusMeters, Math.PI / 2);
                double lift = RazorRangGround.OrbitLift((i + 1) * dt, offset.Z * slope);
                var step = P.ComputeRazorRangFlightStep(i * dt, dt, P.RazorRangOrbitDurationSeconds,
                    P.RazorRangOrbitRadiusMeters, Height + lift, Speed, 1, Math.PI / 2, false, x, y, z, 0, 0, 0, 0, 1);
                x += step.VelocityX * dt;
                z += step.VelocityZ * dt;
                double vy = step.VelocityY;
                y += vy * dt;
                maxSpeed = Math.Max(maxSpeed, Math.Sqrt(step.VelocityX * step.VelocityX + vy * vy + step.VelocityZ * step.VelocityZ));
            }
            check(maxSpeed <= P.RazorRangMaxOrbitSpeedMetersPerSec + 1e-5 && Math.Abs(y - z * slope - Height) < .13,
                $"orbit ramp exit {1 / dt:F0}Hz slope={slope} clearance={y - z * slope:F2} speed={maxSpeed:F2}");
        }
    }

    private static void TestSlope(Action<bool, string> check, double dt, Func<double,double> floor, double bound, string name)
    {
        var ground = new RazorRangGround();
        double x = 0, y = floor(0) + Height, peak = 0;
        double d = RazorRangGround.ProbeSpacing(dt);
        for (double t = 0; t < .65; t += dt)
        {
            double grade = ground.Follow(dt, y, d, floor(x), floor(x + d), floor(x + d * 2));
            double step = Speed * dt / Math.Sqrt(1 + grade * grade);
            x += step;
            y += step * grade;
            peak = Math.Max(peak, Math.Abs(y - floor(x) - Height));
        }
        check(peak < bound, $"clearance {name} {1 / dt:F0}Hz worst error={peak:F3}");
    }
}
