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
            TestUpperLevel(check, dt, 1.12, 4);
            TestUpperLevel(check, dt, 1.12, 4, .35);
            TestUpperLevel(check, dt, 9, 4, .5);
            TestUpperLevel(check, dt, 16, 4, .35);
            TestLockedOverhead(check, dt);
        }

        foreach (var level in new[] {
            RazorRangAscent.Plan(0, 10, 4, 2), // the ground already follows the line to the target
            RazorRangAscent.Plan(4, 10, 0, 4), // no dive to a lower floor
            RazorRangAscent.Plan(0, 10, .6, 0),
            RazorRangAscent.Plan(0, 10, double.NaN, 0) })
            check(level.OrbitLift(.35) == 0, "a ramp, small bump, gap or lower floor does not initiate a high arc");

        var ground = new RazorRangGround();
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
