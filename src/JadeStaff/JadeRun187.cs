#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using static NRFWJadeStaff.JadeStudioCombo;

namespace NRFWJadeStaff
{
    internal enum JadeRunStop { Moving, Contact, Hit, Limit, End }

    // One value per hero and execution. Prediction can clamp its own velocity using
    // a copy, but only a verified tick can latch a stop or consume a button edge.
    internal struct JadeRunState
    {
        internal int Request;
        internal long LastTime;
        internal double Travel;
        internal JadeRunStop Stop;
        internal int StopTick;
        internal bool Queued, Consumed;

        internal bool Matches(int request, long time) => Request == request && LastTime <= time;

        internal static bool PlainAttack(bool wasPressed, int modifiers) =>
            wasPressed && (modifiers & (JadeStaffPolicy.InputModifierSpecial | JadeStaffPolicy.InputModifierSpecialAttackMask)) == 0;

        internal void Finish(int tick, JadeRunStop reason)
        {
            if (Stop != JadeRunStop.Moving) return;
            Stop = reason;
            StopTick = tick;
        }

        internal double LimitStep(int tick, double step, double contact)
        {
            if (Stop != JadeRunStop.Moving || step <= 0) return 0;
            double remaining = Math.Max(0, JadeRun187.Cap - Travel);
            double allowed = Math.Min(step, remaining);
            if (contact <= allowed)
            {
                allowed = Math.Max(0, contact);
                Finish(tick, JadeRunStop.Contact);
            }
            else if (step >= remaining) Finish(tick, JadeRunStop.Limit);
            Travel += allowed;
            return allowed;
        }

        // The Studio tap accepts a new press through source F60, retimed to F48+4/11.
        // An edge between impact and F33 is consumed once at the common pose.
        internal bool Observe(int tick, long time, bool hit, bool attackPressed)
        {
            LastTime = time;
            if (hit) Finish(tick, JadeRunStop.Hit);
            if (time >= JadeStaffPolicy.FrameToRawFP(JadeRun187.Brake)) Finish(tick, JadeRunStop.End);
            if (Stop == JadeRunStop.Moving || tick <= StopTick || Consumed) return false;
            if (attackPressed && time <= JadeStaffPolicy.SecondsToRawFP((48 + 4.0 / 11) / 60))
                Queued = true;
            if (!Queued || time < JadeStaffPolicy.FrameToRawFP(JadeRun187.Branch)) return false;
            Consumed = true;
            return true;
        }
    }

    // Both Studio exports include frame zero. The standalone take has its own landing
    // after the common F33 pose. The chain's preview target must never become a game target.
    internal static class JadeRun187
    {
        internal const int Branch = 33, Last = 187, TapEnd = 59;
        internal const int Launch = 15, Brake = 22;
        internal const double Cap = 5.0, Reach = 0.94;
        internal const string TapFile = "T190-奔跑攻击-59F-加速急刹.motion.json";
        internal const string ChainFile = "T190-奔跑攻击-187F-加速急刹.motion.json";

        internal static string Folder(string local) =>
            Path.Combine(local, "NRFW", "CerimStudio", "exports", "JadeStaff", "T190-奔跑攻击");

        internal static bool IsRun(long guid) =>
            guid is JadeStaffPolicy.ActionRunShadowKickGuid or JadeStaffPolicy.ActionRunFlowerGuid;

        // Travel until the front of the kick reaches a hostile capsule. Distance is
        // measured from the current position, not from a locked or preview target.
        internal static double Contact(double ahead, double side, double height, double radius)
        {
            if (ahead <= 0 || Math.Abs(height) > 1.1) return double.PositiveInfinity;
            const double footHalfWidth = 0.105, referenceRadius = 0.30;
            double width = Math.Clamp(radius, 0.15, 2.5) + footHalfWidth;
            if (Math.Abs(side) >= width) return double.PositiveInfinity;
            double reach = Reach - referenceRadius - footHalfWidth + Math.Sqrt(width * width - side * side);
            return Math.Max(0, ahead - reach);
        }

        // Reproduce Studio's two-stage sampling: ease on source frames 11..26,
        // then interpolate the retimed samples on the 60 Hz action clock.
        internal static double Distance(int frame)
        {
            if (frame <= Launch) return 0;
            if (frame >= Brake) return Cap;
            double s = frame <= 17 ? frame - 4 : 13 + (frame - 17) * 2.6;
            static double Source(int k)
            {
                double t = (k <= 13 ? k - 11 : 2 + (k - 13) * 5.0 / 13) / 7;
                double u = 1 - t;
                return Cap * (t < 0.75 ? t*t*t / 0.5625 : 1 - u*u*u / 0.0625);
            }
            int lo = (int)s;
            return Source(lo) + (Source(lo + 1) - Source(lo)) * (s - lo);
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidDataException(message);
        }

        internal static (JadeMotionClip Tap, JadeMotionClip Flower) Load(string local, string[] names)
        {
            using var tap = Read(Path.Combine(Folder(local), TapFile));
            using var chain = Read(Path.Combine(Folder(local), ChainFile));
            using var rig = Read(Path.Combine(DirectoryFor(local), "bindings.json"));
            return Import(tap.RootElement, chain.RootElement, rig.RootElement, names);
        }

        internal static (JadeMotionClip Tap, JadeMotionClip Flower) Import(
            JsonElement tap, JsonElement chain, JsonElement rig, string[] names)
        {
            Require(names.Length == 21 && names[0] == "spineC1_mainJoint1_JNT", "rush skeleton");
            var opener = Cut(tap, rig, names, false);
            var follow = Cut(chain, rig, names, true);
            static bool Near(Vec3 p, Vec3 q) => Math.Abs(p.X-q.X) + Math.Abs(p.Y-q.Y) + Math.Abs(p.Z-q.Z) < 0.001;
            static bool Same(Quat p, Quat q) => Math.Abs(p.X*q.X + p.Y*q.Y + p.Z*q.Z + p.W*q.W) > 0.99999;
            var staff = opener.WeaponTrack[Branch];
            var start = follow.WeaponTrack[0];
            Require(Near(opener.HipsLocalPosition[Branch], follow.HipsLocalPosition[0]) &&
                Near(staff.LocalPosition, start.LocalPosition) && Near(staff.LocalScale, start.LocalScale) &&
                Same(staff.LocalRotation, start.LocalRotation), "rush handoff");
            for (int j = 0; j < names.Length; j++)
                Require(Same(opener.BoneLocalRotations[Branch * names.Length + j], follow.BoneLocalRotations[j]), "rush joint handoff");
            return (opener, follow);
        }

        private static JadeMotionClip Cut(JsonElement data, JsonElement rig, string[] names, bool chain)
        {
            int last = chain ? Last : TapEnd, start = chain ? Branch : 0, count = last - start + 1;
            var clip = data.GetProperty("clip");
            var mk = data.GetProperty("mk11");
            var rush = data.GetProperty("cerimRush");
            Require(data.GetProperty("format").GetString() == "cerim.motion/1" &&
                mk.GetProperty("char").GetString() == "JAD" && mk.GetProperty("fps").GetInt32() == 60 &&
                mk.GetProperty("frames").GetInt32() == last + 1 &&
                Math.Abs(clip.GetProperty("duration").GetDouble() * 60 - last) < 1e-6 &&
                rush.GetProperty("format").GetString() == "cerim.rush/1" &&
                rush.GetProperty("kind").GetString() == (chain ? "chain" : "tap") &&
                rush.GetProperty("baked").GetBoolean() && rush.GetProperty("curve").GetString() == "brake" &&
                rush.GetProperty("cap").GetDouble() == Cap && rush.GetProperty("reach").GetDouble() == Reach &&
                rush.GetProperty("input").GetProperty("branch").GetInt32() == Branch, "rush take");
            var tracks = clip.GetProperty("tracks").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
            Require(tracks.Count == names.Length + 1, "rush tracks");
            var hip = Samples(tracks[names[0] + ".position"], "values", 3, last);
            var joints = names.Select(n => Samples(tracks[n + ".quaternion"], "values", 4, last)).ToArray();
            var root = Samples(mk.GetProperty("rootMotion"), "positions", 3, last);
            var staff = mk.GetProperty("weaponTracks").GetProperty("run_Staff");
            Require(staff.GetProperty("bone").GetString() == "Root", "rush staff space");
            var pos = Samples(staff, "positions", 3, last);
            var rot = Samples(staff, "rotations", 4, last);
            var lengths = Samples(staff, "lengths", 1, last);
            var hips = new Vec3[count];
            var roots = new Vec3[count];
            var bones = new Quat[count * names.Length];
            var weapon = new WeaponPose6DoF[count];
            var origin = Position(root, start);
            for (int i = 0; i < count; i++)
            {
                int f = start + i;
                hips[i] = Position(hip, f);
                var p = Position(root, f);
                roots[i] = chain ? new Vec3(p.X - origin.X, p.Y - origin.Y, p.Z - origin.Z)
                                 : new Vec3(0, 0, (float)Distance(f));
                Require(lengths[f] is > 0 and <= 1.001f && Math.Abs(roots[i].X) < 1 &&
                    Math.Abs(roots[i].Y) < 1 && roots[i].Z >= -1 && roots[i].Z <= (chain ? 0.001 : Cap), "rush geometry");
                weapon[i] = new WeaponPose6DoF(Position(pos, f), Rotation(rot, f), new Vec3(1, 1, lengths[f]), true);
                for (int j = 0; j < names.Length; j++)
                    bones[i * names.Length + j] = Rotation(joints[j], f);
            }
            var timing = Timing(data.GetProperty("cerimHitWindows"), chain);
            var cues = Enumerable.Range(0, count).ToArray();
            if (!chain) { cues[4] = 14; cues[9] = 17; cues[10] = 20; }
            var steering = JadeStaffPolicy.GetMoveFeelSpec(timing.ActionGuid).SteeringWindows!;
            var studio = new JadeStudioTracks(start, cues, steering, FootTrack(rig, "R", names, hips, bones),
                FootTrack(rig, "L", names, hips, bones));
            var result = new JadeMotionClip
            {
                ClipId = timing.ClipId, FrameCount = count, BoneNames = names, HipsLocalPosition = hips,
                RootPosition = roots, RootYawDeg = new float[count], BoneLocalRotations = bones, WeaponTrack = weapon,
                StudioTiming = timing with { Studio = studio },
            };
            JadeMotionFormat.Validate(result);
            return result;
        }

        private static JadeActionTimingSpec Timing(JsonElement sheet, bool chain)
        {
            var w = sheet.GetProperty("windows");
            Require(sheet.GetProperty("format").GetString() == "cerim.hit-windows/1" &&
                sheet.GetProperty("fps").GetInt32() == 60 && w.GetArrayLength() == (chain ? 9 : 1) &&
                w[0].GetProperty("target").GetString() == "leftFoot" &&
                w[0].GetProperty("endFrame").GetInt32() == Brake, "rush kick");
            if (!chain)
            {
                var kick = JadeStaffPolicy.DefaultRunShadowKickSpec;
                // One native strike ID throughout the sweep. A near contact can occur
                // before the demo dummy's F20.46. Do not add another hit on braking.
                return kick with
                {
                    TotalFrames = TapEnd, StartupFrames = Launch, ActiveFrames = Brake + 1 - Launch,
                    RecoveryFrames = TapEnd - Brake - 1, QueueStartFrame = 49, NextAttackStartFrame = 50,
                    InterruptActionFrame = 50, InterruptMoveFrame = TapEnd, InterruptAllFrame = TapEnd,
                    FallbackRootDeltaZ = Cap, FallbackRootPeakY = 0,
                    HitWindows = new[] { kick.HitWindows[0] with { StartFrame = Launch, EndFrame = Brake,
                        Part = JadeHitPart.LeftFoot, KnockDown = false, KickbackMulti = 0.65 } },
                };
            }

            var finish = JadeStaffPolicy.DefaultB2124Spec;
            var spin = JadeStaffPolicy.DefaultSpinningBoSpec.HitWindows;
            var sweep = finish.HitWindows;
            var hits = new[]
            {
                spin[0], spin[1], spin[2], spin[3] with { KnockDown = false, KickbackMulti = 0.85 },
                sweep[0], sweep[2],
                sweep[2] with { Part = JadeHitPart.RightFoot, DamageCompoundingMod = -0.55 },
                sweep[3] with { Part = JadeHitPart.LeftFoot, DamageCompoundingMod = -0.30 },
            };
            for (int i = 0; i < hits.Length; i++)
            {
                var window = w[i + 1];
                int a = (int)Math.Ceiling(window.GetProperty("startFrame").GetDouble()) - Branch;
                int b = (int)Math.Floor(window.GetProperty("endFrame").GetDouble()) - Branch;
                string part = i < 6 ? "staff" : i == 6 ? "rightFoot" : "leftFoot";
                Require(window.GetProperty("target").GetString() == part && a > (i == 0 ? 0 : hits[i-1].EndFrame)
                    && a <= b && b < 131, "rush hit order");
                hits[i] = hits[i] with { SubDamageId = i, StartFrame = a, EndFrame = b };
            }
            int recovery = hits[^1].EndFrame + 1;
            return finish with
            {
                ClipId = JadeStaffPolicy.ClipRunFlower, ActionGuid = JadeStaffPolicy.ActionRunFlowerGuid,
                TotalFrames = Last - Branch, StartupFrames = hits[0].StartFrame, ActiveFrames = recovery - hits[0].StartFrame,
                RecoveryFrames = Last - Branch - recovery, QueueStartFrame = recovery - 2, NextAttackStartFrame = 131,
                InterruptActionFrame = 131, InterruptMoveFrame = Last - Branch, InterruptAllFrame = Last - Branch,
                StaminaCost = 0, FallbackRootDeltaZ = 0, FallbackRootPeakY = 0, HitWindows = hits,
                EarlyDodgeCancelFrame = -1,
            };
        }
    }
}
