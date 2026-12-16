#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using static NRFWJadeStaff.JadeStudioCombo;

namespace NRFWJadeStaff
{
    // Bake only the unqueued branch. A tap ending at the plant has no kick landing
    // to recover from. Use the take's own opening two-handed guard over settled legs.
    internal static class JadeSpinRecovery
    {
        internal const float RestGrip = .42f;

        private static Vector3 V(Vec3 v) => new(v.X, v.Y, v.Z);
        private static Quaternion Q(Quat q) => new(q.X, q.Y, q.Z, q.W);
        private static Quat RotationOf(Quaternion q) => new(q.X, q.Y, q.Z, q.W);

        // Optional hand data must never invalidate the four playable clips.
        private static bool Components(JsonElement node, string key, int count, out float[] values)
        {
            values = new float[count];
            if (!node.TryGetProperty(key, out var v) || v.ValueKind != JsonValueKind.Array ||
                v.GetArrayLength() != count) return false;
            for (int i = 0; i < count; i++)
                if (v[i].ValueKind != JsonValueKind.Number || !v[i].TryGetSingle(out values[i]) ||
                    !float.IsFinite(values[i])) return false;
            return true;
        }

        private static string? Parent(JsonElement node) =>
            node.TryGetProperty("parent", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

        internal static bool TryBake(JsonElement rig, string[] names, int plant, Vec3[] hips,
            Quat[] bones, WeaponPose6DoF[] staff)
        {
            // Bind once at import. Arm holders between animated joints contribute
            // their rest transforms. The right weapon socket includes a prop offset,
            // so mirror the palm-centred left socket in wrist-local coordinates.
            var bind = rig.GetProperty("bones").EnumerateArray().ToDictionary(b => b.GetProperty("name").GetString()!);
            string wrist = "armR1_mainJoint3_JNT";
            if (!bind.TryGetValue("armL1_hand_weapon_socket", out var left) ||
                Parent(left) != "armL1_mainJoint3_JNT" || Array.IndexOf(names, wrist) < 0 ||
                !Components(left, "position", 3, out var gripOffset)) return false;
            var palm = -V(Position(gripOffset, 0));
            if (palm.Length() is < .02f or > .25f) return false;
            var chain = new List<(int Index, Vector3 Offset, Quaternion BindRotation)>();
            for (string name = wrist; name != names[0];)
            {
                if (chain.Count >= names.Length || !bind.TryGetValue(name, out var b) ||
                    !Components(b, "position", 3, out var position) || Parent(b) is not { } parent) return false;
                var offset = V(Position(position, 0));
                if (offset.Length() > 1) return false;
                int index = Array.IndexOf(names, name);
                var rotation = Quaternion.Identity;
                if (index < 0)
                {
                    if (!Components(b, "rotation", 4, out var q)) return false;
                    rotation = new Quaternion(q[0], -q[1], -q[2], q[3]);
                    if (MathF.Abs(rotation.LengthSquared() - 1) > .01f) return false;
                    rotation = Quaternion.Normalize(rotation);
                }
                chain.Add((index, offset, rotation));
                name = parent;
            }

            int stride = names.Length;
            Vector3 Grip(int frame)
            {
                int start = frame * stride;
                var p = palm;
                foreach (var link in chain)
                    p = link.Offset + Vector3.Transform(p, link.Index < 0 ? link.BindRotation : Q(bones[start + link.Index]));
                return V(hips[frame]) + Vector3.Transform(p, Q(bones[start]));
            }

            int last = hips.Length - 1;
            var startPose = staff[plant];
            var initialLever = Vector3.Transform(V(startPose.LocalPosition) - Grip(plant), Quaternion.Inverse(Q(startPose.LocalRotation)));
            // Different hand calibration or an edited take. Retain its own tracks.
            if (!float.IsFinite(initialLever.LengthSquared()) || initialLever.LengthSquared() >= 1.44f * 1.44f ||
                initialLever.X * initialLever.X + initialLever.Y * initialLever.Y > .05f * .05f) return false;

            // The guard's upper body rotates with the pelvis. Move its staff to the
            // same basis or the left hand will miss when it closes on the shaft.
            var guard = Q(bones[last * stride]) * Quaternion.Inverse(Q(bones[0])) * Q(staff[0].LocalRotation);
            for (int i = plant + 1; i <= last; i++)
            {
                int step = i - plant;
                float t = step / (float)(last - plant);
                float ease = t * t * (3 - 2 * t);
                // Continue the incoming swing briefly, then damp it. Never borrow a
                // frame from the airborne portion or change the F167 handoff.
                float carry = step * MathF.Pow(.5f, step);
                hips[i] = Vec3.Lerp(Vec3.Lerp(hips[plant], hips[plant - 1], -carry), hips[last], ease);
                Quat Turn(Quat from, Quat previous, Quat target) =>
                    Quat.Slerp(Quat.Slerp(from, previous, -carry), target, ease);
                for (int j = 0; j < stride; j++)
                {
                    bool lower = j == 0 || names[j].StartsWith("leg", StringComparison.Ordinal);
                    bones[i * stride + j] = Turn(bones[plant * stride + j], bones[(plant - 1) * stride + j],
                        bones[lower ? last * stride + j : j]);
                }

                var hand = Grip(i);
                var lever = Vector3.Lerp(initialLever, Vector3.UnitZ * RestGrip, ease);
                var rotation = Q(Turn(startPose.LocalRotation, staff[plant - 1].LocalRotation, RotationOf(guard)));
                // Pivot about the palm to lift the planted tip. Moving the centre
                // vertically or scaling the staff would lose the grip or its reach.
                var axis = Vector3.Transform(Vector3.UnitZ, rotation);
                float down = Math.Clamp((hand.Y - .04f) / (1.44f + lever.Z), 0, 1);
                var flat = new Vector3(axis.X, 0, axis.Z);
                if (axis.Y < -down && flat.LengthSquared() > 1e-6f)
                {
                    var lifted = Vector3.Normalize(flat) * MathF.Sqrt(1 - down * down) - Vector3.UnitY * down;
                    var swing = Quaternion.Normalize(new Quaternion(Vector3.Cross(axis, lifted), 1 + Vector3.Dot(axis, lifted)));
                    rotation = Quaternion.Slerp(rotation, swing * rotation, MathF.Min(1, step / 3f));
                }
                var center = hand + Vector3.Transform(lever, rotation);
                staff[i] = new(new Vec3(center.X, center.Y, center.Z), RotationOf(rotation), Vec3.One, true);
            }
            return true;
        }
    }
}
