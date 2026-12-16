#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace NRFWJadeStaff
{
    // Only the stock Studio flurry. Take up the slack between jabs with both elbows.
    // Work on private keys at import, keeping the existing wrist orientations, legs, root
    // and maximum reach. The renderer and collision builder consume the same result.
    internal static class JadeJabMotion
    {
        private sealed record Arm(int Upper, int Lower, int Hand, Vector3 Elbow, Vector3 Wrist,
            (int Index, Quaternion Bind)[] Parents);

        private static Quaternion Q(Quat q) => new(q.X, q.Y, q.Z, q.W);
        private static Quat Key(Quaternion q) => new Quat(q.X, q.Y, q.Z, q.W).Normalized();

        internal static bool TryBake(JsonElement rig, string[] names, Quat[] bones, WeaponPose6DoF[] staff)
        {
            if (staff.Length <= 41 || bones.Length != staff.Length * names.Length) return false;
            var bind = rig.GetProperty("bones").EnumerateArray().ToDictionary(b => b.GetProperty("name").GetString()!);
            var left = Bind("L", names, bind);
            var right = Bind("R", names, bind);
            if (left == null || right == null) return false;

            // Two short, eased pulls. Zero displacement and velocity at the three extensions.
            var adjusted = (Quat[])bones.Clone();
            var poses = (WeaponPose6DoF[])staff.Clone();
            for (int i = 21; i < 41; ++i)
            {
                if (i == 30) continue;
                int peak = i < 30 ? 25 : 35;
                float t = 1 - Math.Abs(i - peak) / (i > peak && peak == 35 ? 6f : 5f);
                float pull = (i < 30 ? .145f : .16f) * t * t * (3 - 2 * t);
                var axis = Vector3.Transform(Vector3.UnitZ, Q(staff[i].LocalRotation));
                if (axis.Z < .75f) return false; // edited take, no longer a forward thrust
                var delta = -pull * axis;
                var row = adjusted.AsSpan(i * names.Length, names.Length);
                if (!Draw(left, row, delta) || !Draw(right, row, delta)) return false;
                var p = staff[i].LocalPosition;
                poses[i] = staff[i] with { LocalPosition = new(p.X + delta.X, p.Y + delta.Y, p.Z + delta.Z) };
            }
            adjusted.CopyTo(bones, 0);
            poses.CopyTo(staff, 0);
            return true;
        }

        private static Arm? Bind(string side, string[] names, Dictionary<string, JsonElement> bind)
        {
            string prefix = "arm" + side + "1_mainJoint";
            int upper = Array.IndexOf(names, prefix + "1_JNT");
            int lower = Array.IndexOf(names, prefix + "2_JNT");
            int hand = Array.IndexOf(names, prefix + "3_JNT");
            if (upper < 0 || lower < 0 || hand < 0) return null;
            var parents = new List<(int, Quaternion)>();
            Vector3 elbow = default, wrist = default;
            string name = names[hand];
            for (int depth = 0; ; ++depth)
            {
                if (depth >= names.Length || !bind.TryGetValue(name, out var node) ||
                    !node.TryGetProperty("scale", out var scale) || !UnitScale(scale)) return null;
                int index = Array.IndexOf(names, name);
                if (depth > 2 && (index == upper || index == lower || index == hand)) return null;
                if (index != upper && index != lower && index != hand)
                {
                    Quaternion q = Quaternion.Identity;
                    if (index < 0)
                    {
                        if (!node.TryGetProperty("rotation", out var r) || !Read(r, 4, out var v)) return null;
                        q = new(v[0], -v[1], -v[2], v[3]);
                        if (Math.Abs(q.LengthSquared() - 1) > .01f) return null;
                    }
                    parents.Add((index, q));
                }
                if (index == 0) break;
                if (!node.TryGetProperty("parent", out var p) || p.ValueKind != JsonValueKind.String) return null;
                name = p.GetString()!;
                if (index == hand || index == lower)
                {
                    if (name != names[index == hand ? lower : upper] ||
                        !node.TryGetProperty("position", out var pos) || !Read(pos, 3, out var xyz)) return null;
                    var offset = new Vector3(-xyz[0], xyz[1], xyz[2]);
                    if (offset.Length() is < .2f or > .55f) return null;
                    if (index == hand) wrist = offset; else elbow = offset;
                }
            }
            return new Arm(upper, lower, hand, elbow, wrist, parents.ToArray());

            static bool UnitScale(JsonElement node) =>
                Read(node, 3, out var v) && v[0] == 1 && v[1] == 1 && v[2] == 1;
            static bool Read(JsonElement node, int count, out float[] v)
            {
                v = new float[count];
                if (node.ValueKind != JsonValueKind.Array || node.GetArrayLength() != count) return false;
                for (int i = 0; i < count; ++i)
                    if (node[i].ValueKind != JsonValueKind.Number || !node[i].TryGetSingle(out v[i]) || !float.IsFinite(v[i])) return false;
                return true;
            }
        }

        // Two-link IK in the shoulder parent's coordinates. Keep the original elbow side and
        // swing each segment through its shortest arc, then undo the forearm swing at the wrist.
        private static bool Draw(Arm arm, Span<Quat> row, Vector3 delta)
        {
            Quaternion parent = Quaternion.Identity;
            foreach (var (index, bind) in arm.Parents)
                parent = (index < 0 ? bind : Q(row[index])) * parent;
            var upper = Q(row[arm.Upper]);
            var lower = upper * Q(row[arm.Lower]);
            var a = Vector3.Transform(arm.Elbow, upper);
            var b = Vector3.Transform(arm.Wrist, lower);
            var target = a + b + Vector3.Transform(delta, Quaternion.Inverse(parent));
            float length = target.Length();
            if (length < .1f) return false;
            var axis = target / length;
            float along = (length * length + a.LengthSquared() - b.LengthSquared()) / (2 * length);
            float height2 = a.LengthSquared() - along * along;
            var pole = a - Vector3.Dot(a, axis) * axis;
            if (height2 < .0001f || pole.LengthSquared() < .0001f) return false;
            var elbow = axis * along + Vector3.Normalize(pole) * MathF.Sqrt(height2);
            var forearm = target - elbow;
            if (Vector3.Dot(a, elbow) <= 0 || Vector3.Dot(b, forearm) <= 0) return false;
            static Quaternion Turn(Vector3 from, Vector3 to) =>
                Quaternion.Normalize(new(Vector3.Cross(from, to), from.Length() * to.Length() + Vector3.Dot(from, to)));
            var newUpper = Turn(a, elbow) * upper;
            var newLower = Turn(b, forearm) * lower;
            row[arm.Upper] = Key(newUpper);
            row[arm.Lower] = Key(Quaternion.Inverse(newUpper) * newLower);
            row[arm.Hand] = Key(Quaternion.Inverse(newLower) * lower * Q(row[arm.Hand]));
            return true;
        }
    }
}
