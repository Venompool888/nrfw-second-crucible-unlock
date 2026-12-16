#nullable enable
using System;
using System.Collections.Generic;
using P = NRFWJadeStaff.JadeStaffPolicy;

namespace NRFWJadeStaff
{
    // Per projectile. Only the orbit exit can acquire a target. Once the final
    // approach starts the horizontal heading is committed, even after a dodge.
    internal struct RazorRangGuide
    {
        private const double Rad = Math.PI / 180;
        private const double CommitDistance = 2.8;
        private const double FadeDistance = 4.5;
        private const double LightDuration = 0.14;

        internal ulong Target { get; private set; }
        internal double X { get; private set; }
        internal double Z { get; private set; }
        private double _age, _turnLeft, _turnRate;
        private bool _second;

        // A live manual lock defines the player's initial aim. Native auto-aim and
        // the forward search are subject to the same cone and turn limits.
        internal RazorRangSoftLockCandidate Begin(bool second, double x, double z,
            double forwardX, double forwardZ, IReadOnlyList<RazorRangSoftLockCandidate> candidates,
            bool manual = false)
        {
            this = default;
            _second = second;
            _turnLeft = (second ? 52 : 10) * Rad;
            double length = Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            X = length > 1e-5 ? forwardX / length : 0;
            Z = length > 1e-5 ? forwardZ / length : 1;
            if (manual && candidates.Count == 1)
            {
                // The controller has already selected a living enemy. Orbit exit
                // can be on the other side of it, and the hero can be moving away.
                var locked = candidates[0];
                double dx = locked.X - x, dz = locked.Z - z;
                double range = Math.Sqrt(dx * dx + dz * dz);
                if (locked.EntityRaw == 0 || !double.IsFinite(range) || range < 1e-5) return default;
                X = dx / range;
                Z = dz / range;
                Target = locked.EntityRaw;
                return locked;
            }

            if (!P.ComputeRazorRangSoftLockAim(x, z, X, Z, candidates, second ? 22 : P.RazorRangSoftLockRadiusMeters,
                second ? Math.Cos(45 * Rad) : P.RazorRangSoftLockMinDot,
                second ? 52 : P.RazorRangSoftLockMaxCorrectionDeg,
                out _, out _, out var chosen)) return default;

            Target = chosen.EntityRaw;
            return chosen;
        }

        internal void Steer(double dt, double x, double z, RazorRangSoftLockCandidate target)
        {
            if (Target == 0 || dt <= 0) return;
            double dx = target.X - x, dz = target.Z - z;
            double along = dx * X + dz * Z;
            double distance = Math.Sqrt(dx * dx + dz * dz);
            if (target.EntityRaw != Target || !double.IsFinite(distance) ||
                along <= CommitDistance || along < distance * 0.34 ||
                (!_second && _age >= LightDuration) || _turnLeft <= 1e-8)
            {
                Target = 0;
                return;
            }

            // Use the simulation clock. Ramp up into a turn, then soften the last
            // few metres. Spend absolute turn, so a zigzag cannot renew the budget.
            dt = Math.Min(dt, _second ? 0.05 : Math.Min(0.05, LightDuration - _age));
            _age += dt;
            double error = Math.Atan2(X * dz - Z * dx, along);
            double limit = (_second ? 225 : 90) * Rad;
            double fade = Math.Clamp((along - CommitDistance) / (FadeDistance - CommitDistance), 0, 1);
            double requested = Math.Clamp(error * (_second ? 26 : 14), -limit, limit);
            double change = limit * dt / 0.045;
            double previousRate = _turnRate;
            _turnRate += Math.Clamp(requested - _turnRate, -change, change);
            double turn = Math.Min(_turnLeft, Math.Abs(error));
            // Integrate the ramp over this tick, including a coarse first tick at 30 Hz.
            double delta = Math.Clamp((previousRate + _turnRate) * 0.5 * dt * fade, -turn, turn);
            _turnLeft -= Math.Abs(delta);
            double c = Math.Cos(delta), s = Math.Sin(delta);
            (X, Z) = (X * c - Z * s, X * s + Z * c);
        }
    }

    // Local terrain under the current heading. A locked upper platform is
    // handled separately so a missing sample never becomes a climb command.
    internal struct RazorRangGround
    {
        private const double Clearance = P.RazorRangChestHeightOffsetMeters;
        private const double MaxGrade = 0.85;
        private double _grade;
        internal bool HasSurface { get; private set; }

        internal static double ProbeSpacing(double dt) =>
            Math.Clamp(P.RazorRangStraightSpeedMetersPerSec * dt, 0.45, 1.25);

        internal const double BlendStart = P.RazorRangOrbitDurationSeconds - 0.10;

        internal static double OrbitLift(double endTime, double rise)
        {
            if (endTime <= BlendStart || !Continuous(0, rise, P.RazorRangOrbitRadiusMeters))
                return 0;
            double blend = Math.Clamp((endTime - BlendStart) / (P.RazorRangOrbitDurationSeconds - BlendStart), 0, 1);
            return rise * blend;
        }

        internal static bool Continuous(double height, double sample, double distance) =>
            double.IsFinite(sample) && Math.Abs(sample - height) <= 0.10 + MaxGrade * distance;

        // Centre, one step ahead and two steps ahead. Dampen small bumps while
        // retaining the exact grade on a uniform ramp. All distances are horizontal.
        internal double Follow(double dt, double y, double distance, double here, double next, double ahead)
        {
            // A short interruption on a slope can leave the projectile outside
            // the usual band. Recover only if both forward samples confirm the ramp.
            double error = here + Clearance - y;
            bool confirmedRamp = Math.Abs(error) <= .95 && Continuous(next, ahead, distance) &&
                error * (next - here) > 0 && (ahead - next) * (next - here) > 0;
            HasSurface = dt > 0 && distance > 0 && double.IsFinite(here) &&
                (Math.Abs(error) <= 0.58 || confirmedRamp) && Continuous(here, next, distance);
            if (!HasSurface) return _grade = 0;

            double rise = next - here;
            if (Continuous(next, ahead, distance))
                rise += (here - 2 * next + ahead) * 0.22;
            double correction = error * (1 - Math.Exp(-28 * dt));
            double desired = Math.Clamp((rise + correction) / distance, -MaxGrade, MaxGrade);
            _grade += (desired - _grade) * (1 - Math.Exp(-78 * dt));
            return _grade;
        }
    }
}
