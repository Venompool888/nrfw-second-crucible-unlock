#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace NRFWJadeStaff
{
    // Import one complete, already retimed, 60 Hz Studio take and split it into 4 controllable
    // taps: B1 (1 hit) -> B2 (3 hits) -> B2124_Spin (1st sweep + overhead spin, 2 hits + grounded tail)
    // -> B2124_Kicks (2nd sweep + pole-vault right + left foot knockdown finisher, 3 hits). Never publish a partial take.
    internal static class JadeStudioCombo
    {
        private const int Last = 254;
        private const int SourceLast = 206;
        private const int SpinRecoveryTailFrames = 28;
        private const double Epsilon = 1e-6;
        internal const double FootHalfLength = 0.191;

        internal static bool IsStaffChain(JadeActionTimingSpec? spec) =>
            spec?.Studio != null && spec.ActionGuid is JadeStaffPolicy.ActionJadeB2Guid
                or JadeStaffPolicy.ActionJadeB2124Guid or JadeStaffPolicy.ActionJadeB2124KicksGuid;

        // GetColliderBaseValues uses Animations[0]'s bone instead of the authored curves when
        // both exist. Require the complete 60 Hz take, including its final interpolation key.
        internal static bool UseColliderCurves(JadeActionTimingSpec spec, JadeMotionClip? clip)
        {
            if (!IsStaffChain(spec)) return false;
            int keys = spec.TotalFrames + 1;
            if (clip?.HasWeaponTrack != true || clip.WeaponTrack.Length != keys ||
                (spec.ActionGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid &&
                    (spec.Studio!.RightFoot.Length != keys || spec.Studio.LeftFoot.Length != keys)))
                throw new InvalidDataException("Incomplete Studio collider tracks for " + spec.ClipId);
            return true;
        }

        internal static long ColliderId(JadeActionTimingSpec spec, JadeHitPart part) =>
            part == JadeHitPart.Staff ? JadeStaffPolicy.RightBladeColliderIdGuid :
            spec.Studio != null && spec.ActionGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid
                ? JadeStaffPolicy.VaultFootColliderIdGuid : JadeStaffPolicy.FootColliderIdGuid;

        private readonly record struct CadenceSpan(int EndAbs, double Rate);

        // Smooth Moon Studios pacing curves: contiguous accelerated regions use zero internal EaseIn/EaseOut
        // because QuantumTimeScaleRegion eases against 1.00x (never between adjacent BaseLines), avoiding V-notch
        // speed stutters at seams and handoffs. Only the unqueued recovery tail eases smoothly out to 1.00x idle.
        private static readonly CadenceSpan[] Opener =
        {
            new(11, JadeStaffPolicy.StudioB1WindupBaseTimeScale),
            new(22, 1.45),
            new(47, 1.55),
        };
        private const double OpenerTailRate = 1.30;

        // Let the two retractions read, then accelerate through the last extension into Spin.
        // At 1.10x this leaves ~104 / 155 ms between contacts, including on the optional B1 route.
        // When B2 opens the 3-stage chain directly, FlurryAsOpener protects F0..11 hold-to-charge windup.
        private static readonly CadenceSpan[] Flurry =
        {
            new(63, 1.30),
            new(83, 1.17),
            new(89, 1.44),
            new(101, 1.70),
        };
        private static readonly CadenceSpan[] FlurryAsOpener =
        {
            new(58, JadeStaffPolicy.StudioB1WindupBaseTimeScale),
            new(63, 1.40),
            new(83, 1.17),
            new(89, 1.44),
            new(101, 1.70),
        };
        private const double FlurryTailRate = 1.35;

        // Stage 3 (1st sweep + overhead spin, F101..167) paces cleanly into the F167 upright valley.
        private static readonly CadenceSpan[] Spin =
        {
            new(130, 1.75),
            new(157, 1.60),
            new(167, 1.65),
        };
        private const double SpinTailRate = 1.40;

        // Stage 4 (2nd low sweep + pole-vault rightFoot + leftFoot knockdown finisher, F167..224 + 30F tail).
        private static readonly CadenceSpan[] Kicks =
        {
            new(191, 1.45),
            new(197, 1.30),
            new(211, 1.35),
            new(224, 1.25),
        };
        private const double KicksTailRate = 1.35;

        internal static JadeTimeScaleRegionSpec[] ApplyCadence(
            JadeActionTimingSpec spec,
            JadeTimeScaleRegionSpec[] speed,
            bool b2IsOpener = !JadeStaffPolicy.DefaultIncludeB1Opener)
        {
            if (spec.Studio is not { UseComboCadence: true } studio || speed.Length == 0) return speed;
            (CadenceSpan[] spans, double tailRate) = spec.ActionGuid switch
            {
                JadeStaffPolicy.ActionJadeB1Guid => (Opener, OpenerTailRate),
                JadeStaffPolicy.ActionJadeB2Guid => (b2IsOpener ? FlurryAsOpener : Flurry, FlurryTailRate),
                JadeStaffPolicy.ActionJadeB2124Guid => (Spin, SpinTailRate),
                JadeStaffPolicy.ActionJadeB2124KicksGuid => (Kicks, KicksTailRate),
                _ => throw new InvalidOperationException("Unknown Studio combo action"),
            };

            // The last region carries the effective multiplier (user config * Hero AttackSpeed * live tuning).
            double multiplier = speed[^1].BaseLine;
            var result = new JadeTimeScaleRegionSpec[spans.Length + 1];
            int start = 0;
            bool protectWindup = spec.ActionGuid == JadeStaffPolicy.ActionJadeB1Guid ||
                (spec.ActionGuid == JadeStaffPolicy.ActionJadeB2Guid && b2IsOpener);
            for (int i = 0; i < spans.Length; i++)
            {
                int end = Math.Clamp(spans[i].EndAbs - studio.Start, start + 1, spec.TotalFrames);
                double rate = multiplier * spans[i].Rate;
                // Protect the Beat-1 F0..11 hold-to-charge window without braking chained B2 taps.
                if (i == 0 && protectWindup)
                    rate = Math.Clamp(rate, JadeStaffPolicy.StudioB1WindupMinTimeScale, JadeStaffPolicy.StudioB1WindupMaxTimeScale);
                else
                    rate = Math.Clamp(rate, 0.30, 3.50);
                result[i] = Region(start, end, rate, easeOutFrames: 0);
                start = end;
            }

            // Unqueued recovery tail eases smoothly out to 1.00x idle at spec.TotalFrames.
            result[^1] = Region(start, spec.TotalFrames, Math.Clamp(multiplier * tailRate, 0.30, 3.50), easeOutFrames: 6);
            return result;

            static JadeTimeScaleRegionSpec Region(int from, int to, double rate, int easeOutFrames)
            {
                int len = Math.Max(1, to - from);
                int eout = Math.Clamp(easeOutFrames, 0, len / 2);
                int outMode = eout > 0 ? JadeStaffPolicy.FPEasingInOutSine : JadeStaffPolicy.FPEasingLinear;
                return new(from, to, rate, JadeStaffPolicy.FPEasingLinear, 0, outMode, eout);
            }
        }

        // Observe the verified action clock across the 4-stage Studio chain. Times are elapsed
        // milliseconds from the first B1 sample, including input delays and hitstop.
        internal sealed class CadenceTrace
        {
            private long previous, startMs;
            private int reports, firstTick, lastPose, localFrame;
            private long? entryStamina, lastStamina;
            private long second, third, fourth, recovery;
            internal bool Finished => reports >= 6;

            internal string? Observe(long action, long timeRaw, int tick, long nowMs, long? staminaRaw = null)
            {
                if (Finished) return null;
                string? result = null;
                if (action != previous)
                {
                    if ((previous == JadeStaffPolicy.ActionJadeB2124KicksGuid && fourth >= 0) ||
                        (previous == JadeStaffPolicy.ActionJadeB2124Guid && third >= 0 && action != JadeStaffPolicy.ActionJadeB2124KicksGuid))
                    {
                        reports++;
                        string next = action == JadeStaffPolicy.ActionJadeB1Guid ? "B1"
                            : action == JadeStaffPolicy.ActionJadeB2Guid ? "B2"
                            : action == 0 ? "idle" : "other";
                        result = $"Studio cadence observed ms from opener: B2={second} Spin={third} Kicks={fourth} F224={recovery}" +
                            $" exit={nowMs - startMs} next={next} lastPose={lastPose} simTicks={tick - firstTick}" +
                            $" localFrame={localFrame} staminaRaw={entryStamina?.ToString() ?? "?"}->{lastStamina?.ToString() ?? "?"}";
                    }
                    if (action == JadeStaffPolicy.ActionJadeB1Guid)
                    {
                        startMs = nowMs;
                        firstTick = tick;
                        second = third = fourth = recovery = -1;
                        lastPose = 0;
                    }
                    else if (action == JadeStaffPolicy.ActionJadeB2Guid)
                    {
                        if (previous == JadeStaffPolicy.ActionJadeB1Guid)
                        {
                            second = nowMs - startMs;
                        }
                        else
                        {
                            startMs = nowMs;
                            firstTick = tick;
                            second = 0;
                            third = fourth = recovery = -1;
                            lastPose = 47;
                        }
                    }
                    else if (action == JadeStaffPolicy.ActionJadeB2124Guid && previous == JadeStaffPolicy.ActionJadeB2Guid && second >= 0)
                        third = nowMs - startMs;
                    else if (action == JadeStaffPolicy.ActionJadeB2124KicksGuid && previous == JadeStaffPolicy.ActionJadeB2124Guid && third >= 0)
                        fourth = nowMs - startMs;
                    else
                        second = third = fourth = -1;
                    entryStamina = staminaRaw;
                    previous = action;
                }

                lastStamina = staminaRaw;
                localFrame = (int)Math.Floor((timeRaw + 0.5) * JadeStaffPolicy.TargetFramerate / JadeStaffPolicy.RawFpOne);
                if (action == JadeStaffPolicy.ActionJadeB2124Guid && third >= 0)
                {
                    lastPose = 101 + Math.Min(localFrame, 66);
                }
                else if (action == JadeStaffPolicy.ActionJadeB2124KicksGuid && fourth >= 0)
                {
                    lastPose = 167 + localFrame;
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
            var defaults = new[]
            {
                JadeStaffPolicy.DefaultB1Spec,
                JadeStaffPolicy.DefaultB2Spec,
                JadeStaffPolicy.DefaultB2124Spec,
                JadeStaffPolicy.DefaultB2124KicksSpec,
            };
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

            var result = new JadeMotionClip[4];
            for (int a = 0; a < 4; a++)
            {
                int start = map.Cuts[a], length = map.Cuts[a + 1] - start;
                int count;
                if (a < 2)
                {
                    var src = templates[a];
                    int pivot = map.SourceCuts[a + 1] - map.SourceCuts[a];
                    count = length + src.FrameCount - pivot;
                }
                else if (a == 2)
                {
                    // Stage 3 branches at F167 upright valley. Only an unqueued tap sees the 28F recovery.
                    count = length + SpinRecoveryTailFrames + 1;
                }
                else
                {
                    // Stage 4 (Kicks) runs F167..254 directly; F224..254 is its built-in 30F recovery tail.
                    count = length + 1;
                }

                var hips = new Vec3[count];
                var roots = new Vec3[count];
                var bones = new Quat[count * names.Length];
                var weapon = new WeaponPose6DoF[count];
                bool twoHandedRecovery = false;
                for (int i = 0; i <= length; i++)
                {
                    int f = start + i;
                    hips[i] = Position(hip, f);
                    roots[i] = Position(root, f);
                    weapon[i] = new(Position(pos, f), Rotation(rot, f), Vec3.One, true);
                    for (int j = 0; j < names.Length; j++)
                        bones[i * names.Length + j] = Rotation(joints[j], f);
                }

                if (a == 1 && map.UseComboCadence)
                    JadeJabMotion.TryBake(rig, names, bones, weapon);

                // A queued action takes over at length. Only an unqueued tap sees the tail.
                if (a < 2)
                {
                    var src = templates[a];
                    int pivot = map.SourceCuts[a + 1] - map.SourceCuts[a];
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
                }
                else if (a == 2)
                {
                    int tailSourceStart = Last - SpinRecoveryTailFrames;
                    var plantedRoot = roots[length];
                    Array.Fill(roots, plantedRoot, length + 1, SpinRecoveryTailFrames);
                    if (map.UseComboCadence)
                    {
                        hips[^1] = Position(hip, Last);
                        for (int j = 0; j < names.Length; j++)
                            bones[(count - 1) * names.Length + j] = Rotation(joints[j], Last);
                        twoHandedRecovery = JadeSpinRecovery.TryBake(rig, names, length, hips, bones, weapon);
                    }
                    // Preserve the previous sampler for custom timing and rigs without the grip chain.
                    for (int i = length + 1; !twoHandedRecovery && i < count; i++)
                    {
                        int step = i - length;
                        int k = Math.Min(Last, tailSourceStart + step);
                        float t = Math.Min(1f, step / 12f);
                        t = t * t * (3 - 2 * t);
                        hips[i] = Vec3.Lerp(hips[length], Position(hip, k), t);
                        var targetStaff = new WeaponPose6DoF(Position(pos, k), Rotation(rot, k), Vec3.One, true);
                        weapon[i] = WeaponPose6DoF.Lerp(weapon[length], targetStaff, t);
                        for (int j = 0; j < names.Length; j++)
                            bones[i * names.Length + j] = Quat.Slerp(bones[length * names.Length + j], Rotation(joints[j], k), t);
                    }
                }

                WeaponPose6DoF[] Foot(string side) => a == 3
                    ? FootTrack(rig, side, names, hips, bones) : Array.Empty<WeaponPose6DoF>();
                result[a] = new JadeMotionClip
                {
                    ClipId = defaults[a].ClipId, FrameCount = count, BoneNames = names, HipsLocalPosition = hips,
                    RootPosition = roots, RootYawDeg = new float[count], BoneLocalRotations = bones, WeaponTrack = weapon,
                    StudioTiming = map.Spec(a, defaults[a], count - 1, Foot("R"), Foot("L")),
                    TwoHandedRecovery = twoHandedRecovery,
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
            internal bool UseComboCadence { get; }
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

                // F94 is a pose boundary inside a live strike; F166 is the last inclusive frame of Spin hit #2.
                // Cut strictly after hits[3].Last (F101) and hits[5].Last (F167) so no swing spans two actions.
                Cuts = new[]
                {
                    0,
                    (int)Math.Round(Project(29)),
                    Math.Max((int)Math.Round(Project(71)), hits[3].Last + 1),
                    hits[5].Last + 1,
                    Last,
                };
                // A different Studio export may still be 254F. Never impose these cadence curves
                // on a differently authored layout, even for just one action.
                UseComboCadence = Cuts[1] == 47 && Cuts[2] == 101 && Cuts[3] == 167 && hits.SequenceEqual(new[]
                {
                    (22, 35), (63, 69), (71, 80), (83, 100), (130, 146), (157, 166), (176, 190), (197, 206), (211, 223)
                });
                Require(hits[0].First > JadeStaffPolicy.ChargeHoldBranchFrame && hits[0].Last < Cuts[1] &&
                    hits[1].First - Cuts[1] > JadeStaffPolicy.ChargeHoldBranchFrame && hits[4].First > Cuts[2] &&
                    hits[5].Last < Cuts[3] && hits[6].First > Cuts[3] &&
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
                int start = Cuts[a], length = Cuts[a + 1] - start;
                int Local(int source) => Math.Max(0, (int)Math.Round(Project(SourceCuts[Math.Min(a, 2)] + source)) - start);

                int[] cues = a == 3
                    ? Enumerable.Range(0, length + 1).ToArray()
                    : Enumerable.Range(0, SourceCuts[a + 1] - SourceCuts[a] + 1)
                        .Select(s => Math.Clamp(Local(s), 0, length))
                        .ToArray();

                int hitCount = a == 0 ? 1 : a == 1 ? 3 : a == 2 ? 2 : 3;
                int hitOffset = a == 0 ? 0 : a == 1 ? 1 : a == 2 ? 4 : 6;
                var windows = new JadeHitWindowSpec[hitCount];
                for (int i = 0; i < hitCount; i++)
                {
                    int index = hitOffset + i;
                    var hit = basis.HitWindows[Math.Min(i, basis.HitWindows.Length - 1)];
                    windows[i] = hit with
                    {
                        SubDamageId = i,
                        StartFrame = hits[index].First - start,
                        EndFrame = hits[index].Last - start,
                    };
                }

                int first = windows[0].StartFrame, recovery = windows[^1].EndFrame + 1;
                int next = a == 3 ? recovery : length;
                int cancel = a == 3 ? next + 6 : next + 1;
                int queue = Math.Min(2, next - 1);
                int earlyDodge = a switch
                {
                    0 => Math.Min(next, windows[0].EndFrame + 8),
                    1 => next,
                    2 => next,
                    _ => next + 4,
                };
                int staminaCost = a == 2 ? 8 : a == 3 ? 10 : basis.StaminaCost;

                // Snap-then-lock steering windows (Bible Rule 3): full snap lock during anticipation, lock off during strike, brief mid-swing re-acquire.
                var steerList = new System.Collections.Generic.List<JadeSteeringWindowSpec>(6);
                void AddSteer(int from, int to, double rate)
                {
                    if (from <= to && to <= total)
                        steerList.Add(new JadeSteeringWindowSpec(from, to, rate));
                }
                AddSteer(0, Math.Max(1, first - 1), 1.25);
                switch (a)
                {
                    case 0:
                        AddSteer(first, windows[0].EndFrame, 0.15);
                        break;
                    case 1:
                        AddSteer(first, windows[0].EndFrame, 0.20);
                        if (windows.Length >= 3)
                        {
                            AddSteer(windows[0].EndFrame + 1, windows[1].StartFrame - 1, 0.55);
                            AddSteer(windows[1].StartFrame, windows[1].EndFrame, 0.20);
                            AddSteer(windows[1].EndFrame + 1, windows[2].StartFrame - 1, 0.55);
                            AddSteer(windows[2].StartFrame, windows[2].EndFrame, 0.15);
                        }
                        break;
                    case 2:
                        AddSteer(first, windows[0].EndFrame, 0.18);
                        if (windows.Length >= 2)
                        {
                            AddSteer(windows[0].EndFrame + 1, windows[1].StartFrame - 1, 0.60);
                            AddSteer(windows[1].StartFrame, windows[1].EndFrame, 0.15);
                        }
                        break;
                    default:
                        AddSteer(first, windows[0].EndFrame, 0.22);
                        if (windows.Length >= 3)
                        {
                            AddSteer(windows[0].EndFrame + 1, windows[1].StartFrame - 1, 0.95);
                            AddSteer(windows[1].StartFrame, windows[1].EndFrame, 0.20);
                            AddSteer(windows[1].EndFrame + 1, windows[2].StartFrame - 1, 0.95);
                            AddSteer(windows[2].StartFrame, windows[2].EndFrame, 0.20);
                        }
                        break;
                }
                JadeSteeringWindowSpec[] steering = steerList.ToArray();

                int moveOffset = Math.Max(1, basis.InterruptMoveFrame - basis.InterruptActionFrame);
                int allOffset = Math.Max(moveOffset + 1, basis.InterruptAllFrame - basis.InterruptActionFrame);
                // Held movement (including a walk after exhaustion) is not a successful
                // combo handoff. Let the two finishers recover unless a real action takes over.
                bool finishRecovery = UseComboCadence && a >= 2;
                Require(queue < next && earlyDodge > 0 && earlyDodge <= cancel && cancel + allOffset < total,
                    "Studio queue or cancel time");
                return basis with
                {
                    TotalFrames = total,
                    StartupFrames = first,
                    ActiveFrames = recovery - first,
                    RecoveryFrames = total - recovery,
                    QueueStartFrame = queue,
                    NextAttackStartFrame = next,
                    InterruptActionFrame = cancel,
                    InterruptMoveFrame = finishRecovery ? total : cancel + moveOffset,
                    InterruptAllFrame = finishRecovery ? total : cancel + allOffset,
                    StaminaCost = staminaCost,
                    HitWindows = windows,
                    Studio = new JadeStudioTracks(start, cues, steering, right, left, UseComboCadence),
                    EarlyDodgeCancelFrame = earlyDodge,
                };
            }
        }
    }
}
