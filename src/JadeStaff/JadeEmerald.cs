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
        internal sealed record Layout(JadeMeshData Grip, JadeMeshData Glass, float Start, float End, float Middle)
        {
            internal int Count => EndLights + (Middle > 0 ? BridgeCore + BridgeHaze : 0);
            internal int Sections => Middle > 0 ? 3 : 2;
            internal (float From, float To) Section(int index) => index switch
            {
                0 => (Start, End),
                1 => (-Start, -End),
                2 when Middle > 0 => (-Middle, Middle),
                _ => throw new ArgumentOutOfRangeException(nameof(index))
            };
        }
        internal readonly record struct Light(Vec3 Position, float Size, byte Alpha, bool Core);
        internal const int Width = 512, Height = 128;
        private const int EndCore = 40, EndHaze = 32, BridgeCore = 12, BridgeHaze = 8;
        private const int EndLights = 2 * (EndCore + EndHaze);

        internal static Layout? Split(JadeMeshData data)
        {
            if (data.Name != "JAD_GEAR_C_005") return null;
            int slot = Array.FindIndex(data.Submeshes, x => x.MaterialSlot == "JAD_GEAR_C_005_Staff");
            if (slot < 0) return null;
            var original = data.Submeshes[slot];
            var metal = new List<int>();
            var crystal = new List<Vec3>();
            var source = original.Indices;
            float start = float.MaxValue, end = 0, middle = 0;
            int positive = 0, negative = 0;
            for (int i = 0; i < source.Length; i += 3)
            {
                var a = data.Positions[source[i]];
                var b = data.Positions[source[i + 1]];
                var c = data.Positions[source[i + 2]];
                float sign = a.Z < 0 ? -1 : 1;
                float min = MathF.Min(a.Z * sign, MathF.Min(b.Z * sign, c.Z * sign));
                float max = MathF.Max(a.Z * sign, MathF.Max(b.Z * sign, c.Z * sign));
                // The short bridge between the two wrapped grips uses the same
                // green emission island as the ends. Ferrules start beyond it.
                float extent = MathF.Max(max, -min);
                if (extent <= .135f)
                {
                    middle = MathF.Max(middle, extent);
                }
                else if (min < .43f || max < 1.43f)
                {
                    metal.Add(source[i]);
                    metal.Add(source[i + 1]);
                    metal.Add(source[i + 2]);
                    continue;
                }
                else
                {
                    if (sign > 0) positive++; else negative++;
                    start = MathF.Min(min, start);
                    end = MathF.Max(max, end);
                }
                crystal.Add(a);
                crystal.Add(b);
                crystal.Add(c);
            }
            if (positive == 0 || positive != negative || metal.Count == 0 ||
                !float.IsFinite(start + end + middle) || start > .46f || end > 1.45f ||
                middle is > 0 and < .13f) return null;

            // Unwrap only the crystal, one triangle at a time. The original end
            // atlases wind in opposite directions and the caps use separate islands.
            var uv = new Vec2[crystal.Count];
            var triangles = new int[uv.Length];
            for (int i = 0; i < uv.Length; ++i)
            {
                var p = crystal[i];
                float angle = MathF.Atan2(p.Y, p.X) / MathF.Tau;
                if (i % 3 != 0) angle -= MathF.Round(angle - uv[i - i % 3].Y);
                float longitudinal = MathF.Abs(p.Z) >= start ? (MathF.Abs(p.Z) - start) / (end - start)
                    : middle > 0 ? .5f + p.Z / (2 * middle) : .5f;
                uv[i] = new Vec2(longitudinal, angle);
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
            return new Layout(grip, shell, start, end, middle);
        }

        internal static JadeFlow Flow(in JadeStaffBeats beats, float frame)
        {
            if (beats.Count == 0) return JadeFlow.Rest;
            for (int i = 0; i < beats.Count; ++i)
                if (beats[i].LightsStaff(frame)) return JadeFlow.Strike;
            return JadeFlow.Quiet;
        }

        // Plague's dim element has AmountIdle=1, the bright element has AmountIdle=0.
        internal static (float Mist, float Accent, bool Sweep) Plague(JadeFlow flow) => flow switch
        {
            JadeFlow.Rest => (1, 0, false),
            JadeFlow.Strike => (1, 1, true),
            _ => (0, 0, false)
        };

        internal static Vec3 PlagueTint(float r, float g, float b)
        {
            // Retain the difference between the very dark particles and the HDR
            // distortion mask. Give the original black specks only a trace of jade.
            float peak = MathF.Max(r, MathF.Max(g, b));
            peak = float.IsFinite(peak) ? Math.Clamp(peak, .018f, 4f) : .018f;
            return new Vec3(.055f * peak, peak, .405f * peak);
        }

        internal const int MoteWidth = 32;
        internal static byte[] MoteSprite()
        {
            var rgba = new byte[MoteWidth * MoteWidth * 4];
            for (int y = 0; y < MoteWidth; y++)
            for (int x = 0; x < MoteWidth; x++)
            {
                float u = (2f * x + 1) / MoteWidth - 1, v = (2f * y + 1) / MoteWidth - 1;
                float r = Math.Max(0, 1 - u * u - v * v);
                int i = (y * MoteWidth + x) * 4;
                rgba[i] = rgba[i + 1] = rgba[i + 2] = (byte)(255 * r);
                rgba[i + 3] = (byte)(255 * r * r);
            }
            return rgba;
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
                float facing = MathF.Cos(a);
                float rim = MathF.Pow(1 - MathF.Abs(facing), 1.4f);
                float fold = 2.3f * MathF.Sin(10*u - 3*a) + .7f * MathF.Sin(67*u + 5*a);
                float veins = .5f + .5f * MathF.Sin(29*u + 4*a + fold);
                float strand = MathF.Pow(.5f + .5f * MathF.Sin(39*u - 7*a + fold + 1.5f*veins), 18);
                float light = MathF.Pow(MathF.Max(0, MathF.Cos(a - .75f + .032f * MathF.Sin(6*u))), 340);
                float glint = MathF.Pow(MathF.Max(0, MathF.Cos(a + 1.12f)), 560);
                float ends = MathF.Max(0, 1 - 65 * MathF.Min(u, 1-u));
                float gleam = MathF.Min(1, light + .68f * glint + .56f * ends + .12f * strand);
                float green = 109 + 41*veins + 25*strand + 31*facing + 72*rim;
                int i = (y * Width + x) * 4;
                rgba[i] = Channel(3 + 20*rim + 139*gleam + 6*veins);
                rgba[i+1] = Channel(green + 116*gleam);
                rgba[i+2] = Channel(.54f*green + 110*gleam + 6*strand);
                rgba[i+3] = Channel(MathF.Min(219, 53 + 120*rim + 109*gleam + 27*veins));
            }
            return rgba;
        }

        // 40 tumbling lights inside each rod plus a continuous, low-alpha haze.
        // Phases depend only on index and scaled time. Idle, pause and pose
        // resampling cannot spawn extra particles or leave them behind in space.
        internal static Light Mote(int i, float time, Layout layout)
        {
            bool center = i >= EndLights;
            int local = center ? i - EndLights : i / 2;
            int firstHaze = center ? BridgeCore : EndCore;
            bool core = local < firstHaze;
            float seed = i * 2.399963f;
            float phase = i * .309017f + time * (.16f + .046f * MathF.Sin(seed));
            float t = phase - MathF.Floor(phase);
            float u = core ? .025f + .95f * t : (local - firstHaze + .5f) / (center ? BridgeHaze : EndHaze);
            float taper = center ? .021f : .020f + .0175f * u;
            float a = seed + time * (1.2f + .70f * MathF.Sin(i)) + 4*t;
            float radius = core ? taper * (.44f + .24f * MathF.Sin(seed + 3*time)) : taper * .18f;
            float flicker = .72f + .28f * MathF.Sin(3.1f*time - seed);
            float fade = core ? MathF.Min(1, 12 * MathF.Min(t, 1-t)) : 1;
            float size = core ? taper * (.18f + (.24f + .17f * MathF.Sin(seed * 3.8f)) * flicker)
                : .108f + .041f * u + .018f * flicker;
            var span = layout.Section(center ? 2 : i & 1);
            float z = span.From + u * (span.To - span.From);
            return new Light(new Vec3(MathF.Cos(a)*radius, MathF.Sin(a)*radius, z),
                size, Channel((core ? 254 : center ? 13 : 24) * flicker * fade), core);
        }

        private static byte Channel(float value) => (byte)Math.Clamp((int)MathF.Round(value), 0, 255);
    }
}
