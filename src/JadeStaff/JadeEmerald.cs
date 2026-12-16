#nullable enable
using System;
using System.Collections.Generic;

namespace NRFWJadeStaff
{
    internal enum JadeFlow { Quiet, Rest, Strike }

    // Only the original classic mesh has this ferrule, tapered crystal and UV layout.
    // Partition complete triangles at the existing seam. Never cut or stretch a face.
    internal static class JadeEmerald
    {
        internal sealed record Layout(JadeMeshData Grip, JadeMeshData Glass, float Start, float End);
        internal readonly record struct Light(Vec3 Position, float Size, byte Alpha, bool Core);
        internal const int Width = 256, Height = 128, Count = 96;

        internal static Layout? Split(JadeMeshData data)
        {
            if (data.Name != "JAD_GEAR_C_005") return null;
            int slot = Array.FindIndex(data.Submeshes, x => x.MaterialSlot == "JAD_GEAR_C_005_Staff");
            if (slot < 0) return null;
            var original = data.Submeshes[slot];
            var metal = new List<int>();
            var crystal = new List<Vec3>();
            var source = original.Indices;
            float start = float.MaxValue, end = 0;
            int positive = 0, negative = 0;
            for (int i = 0; i < source.Length; i += 3)
            {
                var a = data.Positions[source[i]];
                var b = data.Positions[source[i + 1]];
                var c = data.Positions[source[i + 2]];
                float sign = a.Z < 0 ? -1 : 1;
                float min = MathF.Min(a.Z * sign, MathF.Min(b.Z * sign, c.Z * sign));
                float max = MathF.Max(a.Z * sign, MathF.Max(b.Z * sign, c.Z * sign));
                // _Staff contains central grip faces too. Both bevels and end caps
                // belong to the glass. The metal ferrules use a different slot.
                if (min < .43f || max < 1.43f)
                {
                    metal.Add(source[i]);
                    metal.Add(source[i + 1]);
                    metal.Add(source[i + 2]);
                    continue;
                }
                if (sign > 0) positive++; else negative++;
                start = MathF.Min(min, start);
                end = MathF.Max(max, end);
                crystal.Add(a);
                crystal.Add(b);
                crystal.Add(c);
            }
            if (positive == 0 || positive != negative || metal.Count == 0 ||
                !float.IsFinite(start + end) || start > .46f || end > 1.45f) return null;

            // Unwrap only the crystal, one triangle at a time. The original end
            // atlases wind in opposite directions and the caps use separate islands.
            var uv = new Vec2[crystal.Count];
            var triangles = new int[uv.Length];
            for (int i = 0; i < uv.Length; ++i)
            {
                var p = crystal[i];
                float angle = MathF.Atan2(p.Y, p.X) / MathF.Tau;
                if (i % 3 != 0) angle -= MathF.Round(angle - uv[i - i % 3].Y);
                uv[i] = new Vec2((MathF.Abs(p.Z) - start) / (end - start), angle);
                triangles[i] = i;
            }
            var slots = (JadeSubmeshData[])data.Submeshes.Clone();
            slots[slot] = new JadeSubmeshData { MaterialSlot = original.MaterialSlot, Indices = metal.ToArray() };
            var grip = new JadeMeshData
            {
                Name = data.Name + "_Grip", Positions = data.Positions, Bounds = data.Bounds,
                Normals = data.Normals, Tangents = data.Tangents, Uv0 = data.Uv0, ColorsRgba = data.ColorsRgba,
                Submeshes = slots
            };
            var shell = new JadeMeshData
            {
                Name = data.Name + "_Jade", Positions = crystal.ToArray(), Bounds = data.Bounds, Uv0 = uv,
                Submeshes = new[] { new JadeSubmeshData { MaterialSlot = original.MaterialSlot, Indices = triangles } }
            };
            return new Layout(grip, shell, start, end);
        }

        internal static JadeFlow Flow(in JadeStaffBeats beats, float frame)
        {
            if (beats.Count == 0) return JadeFlow.Rest;
            for (int i = 0; i < beats.Count; ++i)
                if (beats[i].DrawsTrail(frame)) return JadeFlow.Strike;
            return JadeFlow.Quiet;
        }

        // The V coordinate follows the viewing direction. Transmit more light
        // through the middle than through the grazing edges of the two-sided shell.
        internal static byte[] GlassMap()
        {
            var rgba = new byte[Width * Height * 4];
            for (int y = 0; y < Height; ++y)
            for (int x = 0; x < Width; ++x)
            {
                float u = (x + .5f) / Width;
                float a = (y + .5f) * MathF.Tau / Height;
                float edge = 1 - MathF.Abs(MathF.Cos(a));
                float rim = edge * edge;
                float veins = .5f + .5f * MathF.Sin(29*u + 4*a + 2*MathF.Sin(10*u - 3*a) + .7f*MathF.Sin(67*u + 5*a));
                float light = MathF.Pow(MathF.Max(0, MathF.Cos(a - .72f + .05f * MathF.Sin(6*u))), 90);
                float glint = MathF.Pow(MathF.Max(0, MathF.Cos(a + 1.03f)), 170);
                float ends = MathF.Max(0, 1 - 45 * MathF.Min(u, 1-u));
                float gleam = MathF.Min(1, light + .48f * glint + .48f * ends);
                int i = (y * Width + x) * 4;
                rgba[i] = Channel(5 + 22*rim + 108*gleam + 6*veins);
                rgba[i+1] = Channel(164 + 45*veins + 42*rim + 78*gleam);
                rgba[i+2] = Channel(83 + 25*veins + 41*rim + 88*gleam);
                rgba[i+3] = Channel(73 + 85*rim + 88*gleam + 22*veins);
            }
            return rgba;
        }

        // 32 tumbling lights inside each rod plus a soft, low-alpha outer haze.
        // Phases depend only on index and scaled time. Idle, pause and pose
        // resampling cannot spawn extra particles or leave them behind in space.
        internal static Light Mote(int i, float time, Layout layout)
        {
            bool core = i < 64;
            float seed = i * 2.399963f;
            float phase = i * .309017f + time * (.16f + .046f * MathF.Sin(seed));
            float t = phase - MathF.Floor(phase);
            float u = .025f + .95f * t;
            float taper = .020f + .0175f * u;
            float a = seed + time * (1.2f + .70f * MathF.Sin(i)) + 4*t;
            float radius = core ? taper * (.36f + .13f * MathF.Sin(seed + 3*time)) : taper * 1.17f;
            float flicker = .72f + .28f * MathF.Sin(3.1f*time - seed);
            float fade = MathF.Min(1, 12 * MathF.Min(t, 1-t));
            float size = core ? taper * (.54f + .4f * flicker) : .125f + .042f * flicker;
            float z = layout.Start + u * (layout.End - layout.Start);
            return new Light(new Vec3(MathF.Cos(a)*radius, MathF.Sin(a)*radius, (i & 1) == 0 ? z : -z),
                size, Channel((core ? 254 : 53) * flicker * fade), core);
        }

        private static byte Channel(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
    }
}
