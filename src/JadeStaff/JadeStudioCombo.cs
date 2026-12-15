#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace NRFWJadeStaff
{
    // Import one complete, already retimed, 60 Hz Studio take. Only the two interrupted
    // actions need recovery samples from the standalone clips. Never publish a partial take.
    internal static class JadeStudioCombo
    {
        private const int Last = 254;
        private const int SourceLast = 206;
        private const double Epsilon = 1e-6;
        internal const double FootHalfLength = 0.191;

        // Absolute Studio frame (exclusive) and elapsed 60 Hz ticks at neutral speed.
        // Keep the action clock shared by pose, root motion, reach, hit windows and cues.
        private static readonly (int End, int Ticks)[] Opener = { (11, 11), (24, 10), (47, 10) };
        private static readonly (int End, int Ticks)[] Flurry = { (58, 11), (63, 3), (71, 10), (83, 10), (101, 12) };
        private static readonly (int End, int Ticks)[] Finish =
        {
            (123, 19), (143, 11), // load, then drive through the first arc (peak F137)
            (166, 17), (186, 10), // carry the middle contact into the second burst (peak F185)
            (200, 11), (218, 14), // 195F take: brief plant, then two seven-tick kicks
        };

        internal static JadeTimeScaleRegionSpec[] ApplyCadence(JadeActionTimingSpec spec, JadeTimeScaleRegionSpec[] speed)
        {
            if (spec.Studio is not { UseComboCadence: true } studio || speed.Length == 0) return speed;
            var spans = spec.ActionGuid switch
            {
                JadeStaffPolicy.ActionJadeB1Guid => Opener,
                JadeStaffPolicy.ActionJadeB2Guid => Flurry,
                JadeStaffPolicy.ActionJadeB2124Guid => Finish,
                _ => throw new InvalidOperationException("Unknown Studio combo action"),
            };
            // A speed override may split off the charge decision. The last region carries
            // the effective multiplier, and the first eleven frames must stay at most 1x.
            double multiplier = speed[^1].BaseLine;
            var result = new JadeTimeScaleRegionSpec[spans.Length + 1];
            int start = 0;
            for (int i = 0; i < spans.Length; i++)
            {
                int end = spans[i].End - studio.Start;
                double rate = multiplier * (end - start) / spans[i].Ticks;
                if (i == 0 && JadeStaffPolicy.SupportsChargeHold(spec.ActionGuid))
                    rate = Math.Min(speed[0].BaseLine, 1);
                result[i] = Region(start, end, Math.Clamp(rate, 0.30, 3.50));
                start = end;
            }
            // Unqueued taps and the loop/release tail keep their original speed.
            result[^1] = Region(start, spec.TotalFrames, multiplier);
            return result;

            static JadeTimeScaleRegionSpec Region(int from, int to, double rate) =>
                new(from, to, rate, JadeStaffPolicy.FPEasingLinear, 0, JadeStaffPolicy.FPEasingLinear, 0);
        }

        // Observe the verified action clock. Times are elapsed milliseconds from the
        // first B1 sample, including input delays and hitstop. Never infer damage or
        // completion from an action id change. Limit output per hero and world.
        internal sealed class CadenceTrace
        {
            private long previous, startMs;
            private int reports, firstTick, lastPose;
            private long second, third, plant, kicks, recovery;
            internal bool Finished => reports >= 6;

            internal string? Observe(long action, long timeRaw, int tick, long nowMs)
            {
                if (Finished) return null;
                string? result = null;
                if (action != previous)
                {
                    if (previous == JadeStaffPolicy.ActionJadeB2124Guid && third >= 0)
                    {
                        reports++;
                        string next = action == JadeStaffPolicy.ActionJadeB1Guid ? "B1" : action == 0 ? "idle" : "other";
                        result = $"Studio cadence observed ms from B1: B2={second} B2124={third} F186={plant} F200={kicks} F224={recovery}" +
                            $" exit={nowMs - startMs} next={next} lastPose={lastPose} simTicks={tick - firstTick}";
                    }
                    if (action == JadeStaffPolicy.ActionJadeB1Guid)
                    {
                        startMs = nowMs;
                        firstTick = tick;
                        second = third = plant = kicks = recovery = -1;
                    }
                    else if (action == JadeStaffPolicy.ActionJadeB2Guid && previous == JadeStaffPolicy.ActionJadeB1Guid)
                        second = nowMs - startMs;
                    else if (action == JadeStaffPolicy.ActionJadeB2124Guid && previous == JadeStaffPolicy.ActionJadeB2Guid && second >= 0)
                        third = nowMs - startMs;
                    else
                        second = third = -1;
                    previous = action;
                }

                if (action == JadeStaffPolicy.ActionJadeB2124Guid && third >= 0)
                {
                    // The final clip starts at source F101. Keep the last actual
                    // pose even if a fast handoff skips the exact F224 sample.
                    lastPose = 101 + (int)Math.Floor((timeRaw + 0.5) * JadeStaffPolicy.TargetFramerate / JadeStaffPolicy.RawFpOne);
                    if (lastPose >= 186 && plant < 0) plant = nowMs - startMs;
                    if (lastPose >= 200 && kicks < 0) kicks = nowMs - startMs;
                    if (lastPose >= 224 && recovery < 0) recovery = nowMs - startMs;
                }
                return result;
            }
        }

        internal static string DirectoryFor(string local) =>
            Path.Combine(local, "NRFW", "CerimStudio", "exports", "JadeStaff", "T190-254F");

        private static void Require(bool valid, string what)
        {
            if (!valid) throw new InvalidDataException(what);
        }

        internal static JsonDocument Read(string path)
        {
            using var file = File.OpenRead(path);
            Require(file.Length is > 0 and <= 4194304, "Studio file size");
            return JsonDocument.Parse(file);
        }

        internal static JadeMotionClip[] Load(string folder, JadeMotionClip b1, JadeMotionClip b2, JadeMotionClip finisher)
        {
            using var motion = Read(Path.Combine(folder, "combo.motion.json"));
            using var timing = Read(Path.Combine(folder, "combo.retime.json"));
            using var rig = Read(Path.Combine(folder, "bindings.json"));
            return Import(motion.RootElement, timing.RootElement, rig.RootElement, b1, b2, finisher);
        }

        internal static JadeMotionClip[] Import(JsonElement data, JsonElement timing, JsonElement rig,
            JadeMotionClip b1, JadeMotionClip b2, JadeMotionClip finisher)
        {
            var templates = new[] { b1, b2, finisher };
            var defaults = new[] { JadeStaffPolicy.DefaultB1Spec, JadeStaffPolicy.DefaultB2Spec, JadeStaffPolicy.DefaultB2124Spec };
            for (int i = 0; i < 3; i++)
            {
                var c = templates[i];
                Require(c.ClipId == defaults[i].ClipId && c.FrameRate == 60 && c.FrameCount == defaults[i].TotalFrames &&
                    c.HasRootMotion && c.HasWeaponTrack && c.BoneNames.SequenceEqual(b1.BoneNames), "Studio base clip");
            }

            var clip = data.GetProperty("clip");
            var mk = data.GetProperty("mk11");
            Require(data.GetProperty("format").GetString() == "cerim.motion/1" &&
                mk.GetProperty("char").GetString() == "JAD" && mk.GetProperty("sourceAnim").GetString() == "B1_B2_B2124" &&
                mk.GetProperty("fps").GetInt32() == 60 && mk.GetProperty("frames").GetInt32() == Last + 1 &&
                Math.Abs(clip.GetProperty("duration").GetDouble() * 60 - Last) < Epsilon, "Studio take");
            var map = new Timeline(timing, data.GetProperty("cerimHitWindows"));
            var names = b1.BoneNames;
            var tracks = clip.GetProperty("tracks").EnumerateArray().ToDictionary(t => t.GetProperty("name").GetString()!);
            Require(names.Length == 21 && tracks.Count == names.Length + 1 && names[0] == "spineC1_mainJoint1_JNT", "Studio skeleton");
            var hip = Samples(tracks[names[0] + ".position"], "values", 3);
            var joints = names.Select(n => Samples(tracks[n + ".quaternion"], "values", 4)).ToArray();
            var root = Samples(mk.GetProperty("rootMotion"), "positions", 3);
            var staff = mk.GetProperty("weaponTracks").GetProperty("jade_b1_b2_b2124_Staff");
            Require(staff.GetProperty("bone").GetString() == "Root", "Studio staff space");
            var pos = Samples(staff, "positions", 3);
            var rot = Samples(staff, "rotations", 4);
            var result = new JadeMotionClip[3];
            for (int a = 0; a < 3; a++)
            {
                int start = map.Cuts[a], length = map.Cuts[a + 1] - start;
                var src = templates[a];
                int pivot = map.SourceCuts[a + 1] - map.SourceCuts[a];
                int count = length + src.FrameCount - pivot;
                var hips = new Vec3[count];
                var roots = new Vec3[count];
                var bones = new Quat[count * names.Length];
                var weapon = new WeaponPose6DoF[count];
                for (int i = 0; i <= length; i++)
                {
                    int f = start + i;
                    hips[i] = Position(hip, f);
                    roots[i] = Position(root, f);
                    weapon[i] = new(Position(pos, f), Rotation(rot, f), Vec3.One, true);
                    for (int j = 0; j < names.Length; j++)
                        bones[i * names.Length + j] = Rotation(joints[j], f);
                }

                // A queued action takes over at length. Only an unqueued tap sees this tail.
                for (int i = length + 1; i < count; i++)
                {
                    int k = pivot + i - length;
                    float t = Math.Min(1f, (i - length) / 8f);
                    t = t * t * (3 - 2 * t);
                    var p = src.RootPosition[k];
                    var o = src.RootPosition[pivot];
                    var end = roots[length];
                    roots[i] = new(end.X + p.X - o.X, end.Y + p.Y - o.Y, end.Z + p.Z - o.Z);
                    hips[i] = Vec3.Lerp(hips[length], src.HipsLocalPosition[k], t);
                    weapon[i] = WeaponPose6DoF.Lerp(weapon[length], src.WeaponTrack[k], t);
                    for (int j = 0; j < names.Length; j++)
                        bones[i * names.Length + j] = Quat.Slerp(bones[length * names.Length + j], src.BoneLocalRotations[k * names.Length + j], t);
                }

                WeaponPose6DoF[] Foot(string side) => a == 2
                    ? FootTrack(rig, side, names, hips, bones) : Array.Empty<WeaponPose6DoF>();
                result[a] = new JadeMotionClip
                {
                    ClipId = src.ClipId, FrameCount = count, BoneNames = names, HipsLocalPosition = hips,
                    RootPosition = roots, RootYawDeg = new float[count], BoneLocalRotations = bones, WeaponTrack = weapon,
                    StudioTiming = map.Spec(a, defaults[a], count - 1, Foot("R"), Foot("L")),
                };
                JadeMotionFormat.Validate(result[a]);
            }
            Require(JadeStaffPolicy.TryResolveB1(result[0], result[1], out _), "Studio B1 handoff");
            return result;
        }

        internal static float[] Samples(JsonElement track, string field, int width, int last = Last)
        {
            if (field == "values")
                Require(track.GetProperty("type").GetString() == (width == 3 ? "vector" : "quaternion"), "Studio track type");
            var times = track.GetProperty("times");
            var values = track.GetProperty(field);
            Require(times.GetArrayLength() == last + 1 && values.GetArrayLength() == width * (last + 1), "Studio track length");
            int f = 0;
            foreach (var t in times.EnumerateArray())
                Require(Math.Abs(t.GetDouble() * 60 - f++) < Epsilon, "Studio track time");
            var data = values.Deserialize<float[]>()!;
            Require(data.All(n => float.IsFinite(n) && Math.Abs(n) < 32), "Studio sample");
            return data;
        }

        // Studio RH -> Unity LH. Reflect once, including root displacement and both ends of a cut.
        internal static Vec3 Position(float[] v, int f) => new(-v[3*f], v[3*f+1], v[3*f+2]);

        internal static Quat Rotation(float[] v, int f)
        {
            var q = new Quat(v[4*f], -v[4*f+1], -v[4*f+2], v[4*f+3]);
            Require(Math.Abs(q.LengthSquared - 1) < 0.01f, "Studio rotation");
            return q.Normalized();
        }

        // Anchor the box to the actual heel/toe pair in the Studio bind rig. Work in
        // root space: the engine already integrates root displacement once per action.
        internal static WeaponPose6DoF[] FootTrack(JsonElement rig, string side, string[] names, Vec3[] hips, Quat[] bones)
        {
            var bind = rig.GetProperty("bones").EnumerateArray().ToDictionary(b => b.GetProperty("name").GetString()!);
            string leg = "leg" + side + "1_mainJoint", foot = "foot" + side + "1_";
            string[] chain = { leg + "Holder_JNT", leg + "1_JNT", leg + "2_JNT", leg + "3_JNT", foot + "ankle_JNT" };
            var offsets = new Vector3[chain.Length];
            var rotations = new Quaternion[chain.Length];
            var indices = new int[chain.Length];
            static Vector3 V(Vec3 v) => new(v.X, v.Y, v.Z);
            static Quaternion Q(Quat q) => new(q.X, q.Y, q.Z, q.W);
            Vector3 Offset(string n, string parent)
            {
                var node = bind[n];
                Require(node.GetProperty("parent").GetString() == parent &&
                    node.GetProperty("scale").Deserialize<float[]>()!.SequenceEqual(new float[] { 1, 1, 1 }), "Studio leg binding");
                var v = Position(node.GetProperty("position").Deserialize<float[]>()!, 0);
                Require(v.IsFinite && V(v).Length() < 1, "Studio leg length");
                return V(v);
            }
            Quaternion Rest(string n) => Q(Rotation(bind[n].GetProperty("rotation").Deserialize<float[]>()!, 0));
            for (int j = 0; j < chain.Length; j++)
            {
                offsets[j] = Offset(chain[j], j == 0 ? names[0] : chain[j - 1]);
                rotations[j] = Rest(chain[j]);
                indices[j] = Array.IndexOf(names, chain[j]);
                Require(j == 0 || j == 4 || indices[j] >= 0, "Studio leg track");
            }
            string toes = foot + "toesJoint_JNT";
            var heel = Offset(foot + "heelJoint_JNT", chain[^1]);
            var tip = Offset(toes, chain[^1]) + Vector3.Transform(Offset(foot + "tipJoint_JNT", toes), Rest(toes));
            var center = (tip + heel) * 0.5f + Vector3.UnitY * 0.038f;
            var axis = tip - heel;
            Require(Math.Abs(axis.Length() / 2 + 0.059 - FootHalfLength) < 0.001 && axis.Z > 0, "Studio foot size");
            axis = Vector3.Normalize(axis);
            var align = Quaternion.Normalize(new Quaternion(Vector3.Cross(Vector3.UnitZ, axis), 1 + axis.Z));
            var result = new WeaponPose6DoF[hips.Length];
            for (int i = 0; i < hips.Length; i++)
            {
                var p = V(hips[i]);
                var q = Q(bones[i * names.Length]);
                for (int j = 0; j < chain.Length; j++)
                {
                    p += Vector3.Transform(offsets[j], q);
                    q *= indices[j] < 0 ? rotations[j] : Q(bones[i * names.Length + indices[j]]);
                }
                p += Vector3.Transform(center, q);
                q = Quaternion.Normalize(q * align);
                result[i] = new(new Vec3(p.X, p.Y, p.Z), new Quat(q.X, q.Y, q.Z, q.W), Vec3.One, true);
            }
            return result;
        }

        private sealed class Timeline
        {
            private readonly bool useComboCadence;
            private readonly (double S, double T)[] keys;
            private readonly (int First, int Last)[] hits = new (int, int)[9];
            internal readonly int[] SourceCuts = { 0, 29, 71, SourceLast };
            internal readonly int[] Cuts;

            internal Timeline(JsonElement retime, JsonElement exported)
            {
                Require(retime.GetProperty("format").GetString() == "cerim.retime/1" &&
                    retime.GetProperty("preset").GetString() == "finish" &&
                    exported.GetProperty("format").GetString() == "cerim.hit-windows/1" &&
                    exported.GetProperty("fps").GetInt32() == 60, "Studio timing format");
                keys = retime.GetProperty("keys").EnumerateArray()
                    .Select(k => (k.GetProperty("s").GetDouble(), k.GetProperty("t").GetDouble())).ToArray();
                Require(keys.Length is >= 2 and <= 255 && keys[0] == (0, 0) && keys[^1] == (SourceLast, Last), "Studio anchors");
                for (int i = 1; i < keys.Length; i++)
                    Require(keys[i].S > keys[i-1].S && keys[i].T > keys[i-1].T && keys[i].T == Math.Round(keys[i].T), "Studio anchor order");

                var source = retime.GetProperty("hitWindows");
                var output = exported.GetProperty("windows");
                Require(source.GetArrayLength() == hits.Length && output.GetArrayLength() == hits.Length, "Studio hit count");
                for (int i = 0; i < hits.Length; i++)
                {
                    string target = i < 7 ? "staff" : i == 7 ? "rightFoot" : "leftFoot";
                    var w = output[i];
                    double first = w.GetProperty("startFrame").GetDouble(), last = w.GetProperty("endFrame").GetDouble();
                    Require(w.GetProperty("target").GetString() == target && source[i].GetProperty("target").GetString() == target &&
                        Math.Abs(Project(source[i].GetProperty("a").GetDouble()) - first) < Epsilon &&
                        Math.Abs(Project(source[i].GetProperty("b").GetDouble()) - last) < Epsilon, "Studio exports disagree");
                    hits[i] = ((int)Math.Ceiling(first - Epsilon), (int)Math.Floor(last + Epsilon));
                    Require(hits[i].First <= hits[i].Last && (i == 0 || hits[i-1].Last < hits[i].First), "Studio hit order");
                }

                // F94 is a pose boundary inside a live strike. Keep F94..100 on B2 so one
                // target cannot be damaged twice by the same swing across two action requests.
                Cuts = new[] { 0, (int)Math.Round(Project(29)), Math.Max((int)Math.Round(Project(71)), hits[3].Last + 1), Last };
                // A different Studio export may still be 254F. Never impose these accents
                // or queue changes on a differently authored layout, even for just one action.
                useComboCadence = Cuts[1] == 47 && Cuts[2] == 101 && hits.SequenceEqual(new[]
                {
                    (22, 35), (63, 69), (71, 80), (83, 100), (130, 146), (157, 166), (176, 190), (197, 206), (211, 223)
                });
                Require(hits[0].First > JadeStaffPolicy.ChargeHoldBranchFrame && hits[0].Last < Cuts[1] &&
                    hits[1].First - Cuts[1] > JadeStaffPolicy.ChargeHoldBranchFrame && hits[4].First > Cuts[2] &&
                    hits[^1].Last + 14 < Last, "Studio handoff");
            }

            private double Project(double source)
            {
                Require(source >= 0 && source <= SourceLast, "Studio source time");
                int i = Array.FindIndex(keys, 1, k => k.S >= source);
                var a = keys[i-1];
                var b = keys[i];
                return a.T + (source - a.S) * (b.T - a.T) / (b.S - a.S);
            }

            internal JadeActionTimingSpec Spec(int a, JadeActionTimingSpec basis, int total,
                WeaponPose6DoF[] right, WeaponPose6DoF[] left)
            {
                int start = Cuts[a], length = Cuts[a+1] - start;
                int Local(int source) => Math.Max(0, (int)Math.Round(Project(SourceCuts[a] + source)) - start);
                var steering = JadeStaffPolicy.GetMoveFeelSpec(basis.ActionGuid).SteeringWindows!
                    .Select(w => new JadeSteeringWindowSpec(Local(w.StartFrame), Local(w.EndFrame), w.PeakMultiplier)).ToArray();
                var cues = Enumerable.Range(0, SourceCuts[a+1] - SourceCuts[a] + 1).Select(Local).ToArray();

                var windows = new JadeHitWindowSpec[a == 0 ? 1 : a == 1 ? 3 : 5];
                for (int i = 0; i < windows.Length; i++)
                {
                    int index = (a == 0 ? 0 : a == 1 ? 1 : 4) + i;
                    var hit = basis.HitWindows[Math.Min(i, basis.HitWindows.Length - 1)];
                    // Split the original 1.15x ender across both contacts. Only the last kick launches.
                    if (index == 7)
                        hit = basis.HitWindows[2] with { Part = JadeHitPart.RightFoot, DamageCompoundingMod = -0.55 };
                    if (index == 8)
                        hit = hit with { Part = JadeHitPart.LeftFoot, DamageCompoundingMod = -0.30 };
                    windows[i] = hit with { SubDamageId = i, StartFrame = hits[index].First - start, EndFrame = hits[index].Last - start };
                }

                int first = windows[0].StartFrame, recovery = windows[^1].EndFrame + 1;
                int next = a == 2 ? Math.Max(recovery, Local(basis.NextAttackStartFrame)) : length;
                int cancel = a == 2 ? next : next + 1;
                int queue = Local(basis.QueueStartFrame);
                if (useComboCadence)
                    queue = Math.Min(queue, a == 2 ? windows[3].EndFrame : JadeStaffPolicy.ChargeHoldBranchFrame + 1);
                Require(queue < next && cancel + basis.InterruptAllFrame - basis.InterruptActionFrame < total,
                    "Studio queue or cancel time");
                return basis with
                {
                    TotalFrames = total, StartupFrames = first, ActiveFrames = recovery - first,
                    RecoveryFrames = total - recovery, QueueStartFrame = queue,
                    NextAttackStartFrame = next, InterruptActionFrame = cancel,
                    InterruptMoveFrame = cancel + basis.InterruptMoveFrame - basis.InterruptActionFrame,
                    InterruptAllFrame = cancel + basis.InterruptAllFrame - basis.InterruptActionFrame,
                    HitWindows = windows, Studio = new JadeStudioTracks(start, cues, steering, right, left, useComboCadence),
                };
            }
        }
    }
}
