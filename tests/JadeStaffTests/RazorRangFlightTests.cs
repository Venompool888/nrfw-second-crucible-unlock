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
        }

        var ground = new RazorRangGround();
        check(ground.Follow(.016, Height, .6, 0, .2, .4) > 0, "anticipates rising ground ahead");
        check(ground.Follow(.016, Height, .6, 0, double.NaN, .4) == 0, "no floor holds height");
        check(ground.Follow(.016, Height, .6, 0, -3, -3) == 0, "no diving at a cliff");
        check(ground.Follow(.016, Height, .6, 0, 2, 2) == 0, "no climbing walls");
        check(ground.Follow(.016, Height, .6, -4, -4, -4) == 0, "no switch to the layer below a bridge");
        check(ground.Follow(.016, Height, .6, 0, 0, 4) == 0, "invalid preview does not drag the path onto a ledge");
        check(ground.Follow(.016, Height, .6, double.NaN, 0, 0) == 0, "missing centre height is safe");
    }

    private static void TestSlope(Action<bool, string> check, double dt, Func<double,double> floor, double bound, string name)
    {
        var ground = new RazorRangGround();
        double x = 0, y = floor(0) + Height, peak = 0;
        double d = Math.Clamp(Speed * dt, .45, 1.25);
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
