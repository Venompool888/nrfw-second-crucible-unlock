#nullable enable
using System;
using System.Collections.Generic;
using P = NRFWJadeStaff.JadeStaffPolicy;

namespace NRFWJadeStaff
{
    // The second action can start before the first blade leaves orbit. Only
    // these two throws share the confirmed release, never a hero-wide cache.
    internal sealed class RazorRangPair
    {
        internal ulong Projectile { get; private set; }
        internal ulong Target { get; private set; }

        internal void Publish(ulong projectile, ulong target) => (Projectile, Target) = (projectile, target);

        internal void Rewind(ulong projectile)
        {
            if (Projectile == projectile) (Projectile, Target) = (0, 0);
        }
    }

    // Store identity only. At the point of use the simulation must validate that
    // the same enemy is still alive and hostile, and read its current transform.
    internal struct RazorRangIntent
    {
        internal ulong Manual { get; private set; }
        internal ulong Preferred { get; private set; }
        internal ulong InitialPreferred { get; private set; }
        internal bool MoveInput { get; private set; }
        internal ulong Preview;
        // A confirmed preview belongs only to this projectile. If the player
        // is moving, the native aim at cast start precedes later soft changes.
        internal readonly ulong Selected => Preview != 0 ? Preview : MoveInput ? InitialPreferred : 0;
        internal readonly ulong Replacement => MoveInput && Preferred != Selected ? Preferred : 0;
        internal RazorRangPair? Pair;

        internal void Observe(ulong manual, ulong preferred, bool moving = false)
        {
            MoveInput |= moving;
            if (manual != 0) Manual = manual;
            if (InitialPreferred == 0) InitialPreferred = preferred;
            if (preferred != 0) Preferred = preferred;
        }

        internal readonly RazorRangSoftLockCandidate ResolveLock(bool second, double x, double y, double z,
            RazorRangSoftLockCandidate manual, RazorRangSoftLockCandidate first, out string chain)
        {
            ulong original = second ? Pair?.Target ?? 0 : 0;
            if (original == 0) { chain = "none"; return manual; }
            if (manual.EntityRaw != 0)
            {
                chain = manual.EntityRaw == original ? "manual" : "retarget";
                return manual;
            }
            if (first.EntityRaw != original) { chain = "unavailable"; return default; }
            double dx = first.X - x, dz = first.Z - z, dy = first.Y - y;
            double planar = dx * dx + dz * dz;
            double squared = planar + dy * dy;
            if (!double.IsFinite(squared) || planar < 1e-10) { chain = "direction"; return default; }
            if (planar > RazorRangGuide.FollowRange * RazorRangGuide.FollowRange ||
                squared > P.RazorRangFlightReach * P.RazorRangFlightReach)
            {
                chain = "range";
                return default;
            }
            chain = "kept";
            return first;
        }
    }

    internal sealed class RazorRangCast
    {
        private RazorRangIntent _intent;
        private int _frame = -1, _request;
        private long _time;
        private bool _second;
        internal bool FollowUpQueued;

        private bool Current(int frame) => _frame >= 0 && frame >= _frame && frame - _frame <= 1;

        internal void Observe(int frame, bool second, int request, long time, ulong manual, ulong preferred, bool moving = false)
        {
            bool current = Current(frame);
            if (!current || _second != second || request != _request || time < _time)
            {
                if (!current || _second || !second || !FollowUpQueued)
                    _intent = second ? default : new RazorRangIntent { Pair = new RazorRangPair() };
                FollowUpQueued = false;
            }
            (_frame, _second, _request, _time) = (frame, second, request, time);
            _intent.Observe(manual, preferred, moving);
        }

        // Copy controller intent by value. Only the release identity is shared.
        internal RazorRangIntent Capture(int frame, bool second, int request, long time) =>
            Current(frame) && second == _second && request == _request && time >= _time ? _intent : default;
    }

    // Diagnostic only. Project the origin onto each segment of the relative
    // horizontal path, then interpolate vertical separation at that same time.
    internal struct RazorRangApproach
    {
        internal double Time, Horizontal, Vertical;
        private double _x, _y, _z;
        private bool _started, _hasMinimum;
        private double _minimumTime, _minimumSquared, _minimumY;

        internal bool Observe(double time, double x, double y, double z, double headingX = 0, double headingZ = 0)
        {
            double dx = x - _x, dz = z - _z;
            double squared = dx * dx + dz * dz;
            if (_started && squared > 1e-10)
            {
                double u = -(_x * dx + _z * dz) / squared;
                if (u <= 1)
                {
                    u = Math.Max(0, u);
                    double px = _x + u * dx, pz = _z + u * dz;
                    double separation = px * px + pz * pz;
                    if (!_hasMinimum || separation < _minimumSquared)
                    {
                        _hasMinimum = true;
                        _minimumTime = Time + u * (time - Time);
                        _minimumSquared = separation;
                        _minimumY = _y + u * (y - _y);
                    }
                    // A sidestep can create a local minimum before the blade
                    // reaches the enemy. Keep sampling until it passes.
                    if (x * headingX + z * headingZ >= 0)
                    {
                        (Time, Horizontal, Vertical) = (_minimumTime, Math.Sqrt(_minimumSquared), _minimumY);
                        return true;
                    }
                }
            }
            _started = true;
            (_x, _y, _z) = (x, y, z);
            (Time, Horizontal, Vertical) = (time, Math.Sqrt(x * x + z * z), y);
            return false;
        }
    }

    // Per projectile. Only the orbit and its exit can acquire a target. Once the final
    // approach starts the horizontal heading is committed, even after a dodge.
    internal struct RazorRangGuide
    {
        private const double Rad = Math.PI / 180;
        private const double CommitDistance = 2.8;
        private const double FadeDistance = 4.5;
        private const double LightDuration = 0.14;
        private const double RampSeconds = .045;
        private const double LightRate = 90 * Rad;
        private const double FollowRate = 225 * Rad;
        internal const double FollowRange = 22;

        internal ulong Target { get; private set; }
        internal double X { get; private set; }
        internal double Z { get; private set; }
        private double _age, _turnLeft, _turnRate;
        private double _lastX, _lastZ;
        private bool _second, _lead;

        internal static double Range(bool second) => second ? FollowRange : P.RazorRangSoftLockRadiusMeters;
        internal static double MinDot(bool second) => second ? Math.Cos(45 * Rad) : P.RazorRangSoftLockMinDot;

        // A known enemy can stay selected while the caster strafes or backs
        // away. Only this specific identity can bypass the new-target cone.
        internal RazorRangSoftLockCandidate BeginSelected(bool second, double x, double y, double z,
            double forwardX, double forwardZ, in RazorRangIntent intent,
            IReadOnlyList<RazorRangSoftLockCandidate> candidates, out RazorRangEligibility gate, bool afterLoss = false)
        {
            Start(second, forwardX, forwardZ);
            gate = RazorRangEligibility.Invalid;
            ulong expected = afterLoss ? intent.Replacement : intent.Selected;
            if (expected == 0 || candidates.Count != 1 || candidates[0].EntityRaw != expected)
                return default;
            var enemy = candidates[0];
            double range = intent.MoveInput ? FollowRange : Range(second);
            gate = enemy.Assess(x, z, X, Z, range, MinDot(second), y, out _, out double dot, checkFacing: false);
            if (gate is not (RazorRangEligibility.Normal or RazorRangEligibility.Ledge)) return default;
            // Standing casts keep their original assist. During movement, start
            // from the live bearing, even just inside the old cone boundary.
            if (!intent.MoveInput && dot >= MinDot(second))
                return Begin(second, x, z, forwardX, forwardZ, candidates, groundY: y);
            return AimAtKnown(x, z, enemy, allowArc: true);
        }

        private void Start(bool second, double forwardX, double forwardZ)
        {
            this = default;
            _second = second;
            _turnLeft = (second ? 52 : 10) * Rad;
            double length = Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            X = length > 1e-5 ? forwardX / length : 0;
            Z = length > 1e-5 ? forwardZ / length : 1;
        }

        private RazorRangSoftLockCandidate AimAtKnown(double x, double z, RazorRangSoftLockCandidate enemy, bool allowArc)
        {
            double dx = enemy.X - x, dz = enemy.Z - z;
            double range = Math.Sqrt(dx * dx + dz * dz);
            if (enemy.EntityRaw == 0 || !double.IsFinite(range) || range < 1e-5) return default;
            double offset = 0;
            if (allowArc && X * dx + Z * dz >= range * MinDot(_second))
            {
                // Leave a small recoverable arc only on forward throws. The
                // light guide has less time to correct before it must coast.
                double secondsLeft = Math.Max(0, (range - CommitDistance) / P.RazorRangStraightSpeedMetersPerSec
                    - RampSeconds * .5);
                double arc = _second ? Math.Min(8 * Rad, secondsLeft * FollowRate * .35)
                    : Math.Min(LightDuration, secondsLeft) * LightRate * .18;
                offset = Math.Clamp(Math.Atan2(dx * Z - dz * X, dx * X + dz * Z), -arc, arc);
            }
            X = dx / range;
            Z = dz / range;
            if (offset != 0) Rotate(offset);
            _lead = true;
            (_lastX, _lastZ) = (enemy.X, enemy.Z);
            Target = enemy.EntityRaw;
            return enemy;
        }

        internal RazorRangSoftLockCandidate Begin(bool second, double x, double z,
            double forwardX, double forwardZ, IReadOnlyList<RazorRangSoftLockCandidate> candidates,
            bool manual = false, double? preferredHeading = null, double? groundY = null, bool inherited = false)
        {
            Start(second, forwardX, forwardZ);
            if ((manual || (inherited && second)) && candidates.Count == 1)
                return AimAtKnown(x, z, candidates[0], allowArc: !manual);

            if (!P.ComputeRazorRangSoftLockAim(x, z, X, Z, candidates, Range(second), MinDot(second),
                second ? 52 : P.RazorRangSoftLockMaxCorrectionDeg,
                out double assistedX, out double assistedZ, out var chosen, groundY))
            {
                // Only the native target observed on this throw can use the
                // original cone. Never scan again behind the player's back.
                if (!preferredHeading.HasValue || candidates.Count != 1) return default;
                var original = new RazorRangGuide();
                var retained = original.Begin(second, x, z, Math.Cos(preferredHeading.Value),
                    Math.Sin(preferredHeading.Value), candidates, groundY: groundY);
                if (retained.EntityRaw != 0) this = original;
                return retained;
            }

            // Reserve only the part of the turn we can actually fly before the
            // close-range commit. A nearby enemy may already be inside it.
            double toX = chosen.X - x, toZ = chosen.Z - z;
            double distance = Math.Sqrt(toX * toX + toZ * toZ);
            double seconds = Math.Max(0, (distance - CommitDistance) / P.RazorRangStraightSpeedMetersPerSec
                - RampSeconds * .5);
            // Following a curved path costs more than the initial bearing error.
            // Keep some budget for changes to the bearing as the enemy moves.
            double bend = second ? Math.Min(_turnLeft * .5, seconds * FollowRate * .43)
                : Math.Min(_turnLeft, seconds * LightRate * .70);
            double bearing = Math.Atan2(X * toZ - Z * toX, X * toX + Z * toZ);
            double assist = Math.Atan2(X * assistedZ - Z * assistedX, X * assistedX + Z * assistedZ);
            double launch = Math.CopySign(Math.Min(Math.Abs(assist), Math.Max(0, Math.Abs(bearing) - bend)), bearing);
            Rotate(launch);
            // The light assist already has its own 18 degree cap. Spending
            // its ten degrees of in-flight guidance here would erase the arc.
            if (second) _turnLeft = Math.Max(0, _turnLeft - Math.Abs(launch));
            (_lastX, _lastZ) = (chosen.X, chosen.Z);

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

            // Compensate for ordinary walking during the flight. Check the
            // *actual* approach first. Never extrapolate a dash or a teleport.
            double vx = (target.X - _lastX) / dt, vz = (target.Z - _lastZ) / dt;
            (_lastX, _lastZ) = (target.X, target.Z);
            // Let a fast lateral evade break the light guide immediately.
            // The follow-up can still correct until its final approach.
            if (!_second && Math.Abs(vx * Z - vz * X) > 8)
            {
                Target = 0;
                return;
            }
            if (_lead && vx * vx + vz * vz <= 5 * 5)
            {
                double lead = Math.Min(.35, distance / P.RazorRangStraightSpeedMetersPerSec);
                dx += vx * lead;
                dz += vz * lead;
                along = dx * X + dz * Z;
            }

            // Use the simulation clock. Ramp up into a turn, then soften the last
            // few metres. Spend absolute turn, so a zigzag cannot renew the budget.
            dt = Math.Min(dt, _second ? 0.05 : Math.Min(0.05, LightDuration - _age));
            _age += dt;
            double error = Math.Atan2(X * dz - Z * dx, along);
            double limit = _second ? FollowRate : LightRate;
            double fade = Math.Clamp((along - CommitDistance) / (FadeDistance - CommitDistance), 0, 1);
            double requested = Math.Clamp(error * (_second ? 26 : 14), -limit, limit);
            double change = limit * dt / RampSeconds;
            double previousRate = _turnRate;
            _turnRate += Math.Clamp(requested - _turnRate, -change, change);
            double turn = Math.Min(_turnLeft, Math.Abs(error));
            // Integrate the ramp over this tick, including a coarse first tick at 30 Hz.
            double delta = Math.Clamp((previousRate + _turnRate) * 0.5 * dt * fade, -turn, turn);
            _turnLeft -= Math.Abs(delta);
            Rotate(delta);
        }

        private void Rotate(double delta)
        {
            double c = Math.Cos(delta), s = Math.Sin(delta);
            (X, Z) = (X * c - Z * s, X * s + Z * c);
        }
    }

    // Fixed vertical reference for upper platforms and breaks in the terrain.
    // Never resample the target height after release.
    internal struct RazorRangAscent
    {
        internal const double HalfOrbit = P.RazorRangOrbitDurationSeconds * .5;
        internal const double MinRise = 1.2;
        private double _lift, _startX, _startY, _startZ, _rise, _range, _crest;
        internal bool Planned => _lift > 0;
        private double _gapStart, _gapY;
        internal bool Active => Planned && _range > 0;
        internal bool Bridging { get; private set; }

        internal static RazorRangAscent Plan(double baseY, double range, double targetY, double midpoint)
        {
            double rise = targetY - baseY;
            if (!double.IsFinite(rise) || rise < MinRise || !double.IsFinite(range) || range < 0 ||
                (rise <= .85 * range && Math.Abs(midpoint - baseY - rise * .5) < .35))
                return default;
            // Reserve more of the climb for the orbit when the ledge is close.
            return new RazorRangAscent { _lift = P.RazorRangLift(rise, range) };
        }

        internal double OrbitLift(double time)
        {
            double t = Math.Clamp((time - HalfOrbit) / HalfOrbit, 0, 1);
            // Zero entry slope and at most 21.5 m/s vertical speed at release,
            // leaving room for circular movement under the 3D speed limit.
            return _lift * t * t * (1.25 - .25 * t);
        }

        internal void Launch(double x, double y, double z, RazorRangSoftLockCandidate target, double platformStart = .8)
        {
            _range = 0;
            Bridging = false;
            if (target.EntityRaw == 0) return;
            double dx = target.X - x, dz = target.Z - z;
            double range = Math.Sqrt(dx * dx + dz * dz);
            double rise = target.Y + P.RazorRangChestHeightOffsetMeters - y;
            if (!double.IsFinite(range) || range < 1e-5 || !double.IsFinite(rise)) return;
            if (rise <= 0) _lift = 0;
            (_startX, _startY, _startZ, _range, _rise) = (x, y, z, range, rise);
            _crest = range * (double.IsFinite(platformStart) ? Math.Clamp(platformStart, .25, .8) : .8);
        }

        internal double Grade(double dt, double x, double y, double z, double terrainGrade, bool hasSurface = false)
        {
            if (_range <= 0 || dt <= 0) return terrainGrade;
            double dx = x - _startX, dz = z - _startZ;
            double travelled = Math.Sqrt(dx * dx + dz * dz);
            if (travelled >= _range)
            {
                _range = 0;
                Bridging = false;
                return terrainGrade;
            }

            if (!Planned)
            {
                if (hasSurface)
                {
                    Bridging = false;
                    return terrainGrade;
                }
                // Interpolate over a missing surface to the altitude recorded at
                // release. Never chase the live target vertically after a dodge.
                if (!Bridging)
                {
                    if (Math.Abs(_startY + _rise - y) > .85 * (_range - travelled) + .1) return 0;
                    _gapStart = travelled;
                    _gapY = y;
                    Bridging = true;
                }
                double span = _range - _gapStart;
                double height = _startY + _rise - _gapY;
                double run = dt * P.RazorRangStraightSpeedMetersPerSec;
                double u = Math.Clamp((travelled - _gapStart + run) / span, 0, 1);
                double desired = _gapY + height * u * u * (3 - 2 * u);
                double sin = Math.Clamp((desired - y) / run, -.6, .6);
                return sin / Math.Sqrt(1 - sin * sin);
            }

            // Level out before the lip. Solve for the pitch of a constant-speed
            // step on the cubic, including short, steep shots at coarse tick rates.
            double step = dt * P.RazorRangStraightSpeedMetersPerSec;
            // The native sweep is a straight chord between samples. Aim a
            // fraction of a tick ahead so it does not cut under the curved crest.
            double crest = Math.Max(.25 * _range, _crest - .25 * step);
            double low = 0, high = P.RazorRangMaxGrade;
            for (int i = 0; i < 12; i++)
            {
                double pitch = (low + high) * .5;
                double run = step / Math.Sqrt(1 + pitch * pitch);
                double t = Math.Min(1, (travelled + run) / crest);
                double desiredY = _startY + _rise * t * (.65 + t * (1.7 - 1.35 * t));
                if (y + pitch * run < desiredY) low = pitch;
                else high = pitch;
            }
            return Math.Max(terrainGrade, low);
        }
    }

    // Local terrain under the current heading. The caller decides how to
    // handle gaps, so missing data alone can never cause a change of level.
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
