#nullable enable
using System;
using System.Numerics;

namespace NRFWJadeStaff
{
    internal static class JadeRuneArt
    {
        internal const int Size = 256;
        private const int Grid = Size * 2;
        private const byte Cut = 0, Ivory = 1, Jade = 2;

        // Original silhouettes in a 256-unit, top-down drawing space. Only the
        // engraving mask needs supersampling. Texture rows are bottom-up in Unity.
        internal static byte[]? Render(string key)
        {
            var art = new Engraving();
            switch (key)
            {
                case JadeStaffPolicy.IconKeyRazorRang:
                    for (int i = 0; i < 3; i++)
                    {
                        float angle = i * 120;
                        art.Paint(Ivory, angle, 113,118, 110,103, 111,90, 117,75, 128,62,
                            143,52, 155,48, 149,58, 144,69, 141,82, 141,97, 145,110, 137,122);
                        art.Paint(Cut, angle, 121,106, 120,91, 125,78, 135,67, 129,80, 126,94);
                        art.Paint(Ivory, angle, 66,108, 70,94, 80,79, 95,66, 112,59,
                            97,70, 86,85, 80,99, 78,111, 74,105, 66,123);
                    }
                    art.Gem(128, 128, 22);
                    break;

                case JadeStaffPolicy.IconKeySpinningBo:
                    for (int i = 0; i < 2; i++)
                    {
                        float angle = i * 180;
                        art.Paint(Ivory, angle, 57,140, 56,123, 59,106, 65,92, 78,76, 92,66,
                            109,59, 127,57, 142,59, 159,65, 142,64, 125,66, 107,72, 93,81,
                            83,94, 76,108, 73,119, 80,113, 65,153, 63,138, 58,146);
                        art.Paint(Ivory, angle, 78,141, 81,121, 88,105, 97,95, 110,88,
                            127,85, 108,94, 96,106, 89,121, 83,147, 82,135);
                    }
                    art.Staff(43, 55, 201);
                    art.Gem(128, 128, 16);
                    break;

                case JadeStaffPolicy.IconKeyStaffSlam:
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        art.Mirror = sign;
                        art.Paint(Ivory, 0, 117,151, 97,147, 77,140, 68,133, 67,127,
                            74,120, 90,115, 72,116, 58,121, 51,128, 53,135, 65,145,
                            87,153, 104,155, 90,151);
                        art.Paint(Ivory, 0, 118,141, 85,127, 105,130, 84,97, 105,114, 108,99);
                        art.Paint(Ivory, 0, 126,154, 98,173, 108,173, 92,185, 121,170,
                            112,168);
                        art.Paint(Ivory, 0, 62,151, 84,162, 74,162);
                        art.Paint(Ivory, 0, 63,107, 56,97, 68,101);
                        art.Paint(Ivory, 0, 88,83, 99,94, 102,79);
                    }
                    art.Paint(Ivory, 0, 132,154, 119,188, 128,183, 121,214, 142,171, 131,176);
                    art.Staff(0, 39, 139);
                    art.Gem(128, 143, 16);
                    break;

                default: return null;
            }
            return art.Shade();
        }

        private sealed class Engraving
        {
            internal int Mirror = 1;
            private readonly byte[] _mask = new byte[Grid * Grid];

            internal void Staff(float angle, int top, int bottom)
            {
                Paint(Ivory, angle, 120,top, 136,top, 138,top+7, 135,top+13, 134,bottom-12,
                    138,bottom-7, 136,bottom, 120,bottom, 118,bottom-7, 122,bottom-12, 121,top+13, 118,top+7);
                foreach (int y in new[] { top+9, top+15, bottom-16, bottom-10 })
                    Paint(Cut, angle, 115,y+1, 141,y-2, 141,y+1, 115,y+4);
                Paint(Cut, angle, 130,top+21, 132,top+19, 131,bottom-21, 129,bottom-18);
            }

            internal void Gem(int x, int y, int radius)
            {
                foreach (byte ink in new[] { Cut, Ivory, Cut, Jade })
                {
                    int r = radius;
                    Paint(ink, 0, x,y-r, x+r,y, x,y+r, x-r,y);
                    radius -= ink == Ivory ? 5 : 3;
                }
            }

            // Even/odd scan conversion supports concave cuts and rotated repeats.
            internal void Paint(byte ink, float degrees, params int[] xy)
            {
                var points = new Vector2[xy.Length / 2];
                var turn = Matrix3x2.CreateRotation(degrees * MathF.PI / 180);
                for (int i = 0; i < points.Length; i++)
                {
                    var p = new Vector2(Mirror * (xy[2*i] - 128), xy[2*i+1] - 128);
                    points[i] = 2 * (Vector2.Transform(p, turn) + new Vector2(128));
                }
                var crossings = new float[points.Length];
                for (int row = 0; row < Grid; row++)
                {
                    float y = row + 0.5f;
                    int count = 0;
                    var a = points[^1];
                    foreach (var b in points)
                    {
                        if ((a.Y > y) != (b.Y > y))
                            crossings[count++] = a.X + (b.X - a.X) * (y - a.Y) / (b.Y - a.Y);
                        a = b;
                    }
                    Array.Sort(crossings, 0, count);
                    for (int i = 0; i < count; i += 2)
                    {
                        int start = Math.Clamp((int)MathF.Round(crossings[i]), 0, Grid);
                        int end = Math.Clamp((int)MathF.Round(crossings[i+1]), 0, Grid);
                        Array.Fill(_mask, ink, row * Grid + start, end - start);
                    }
                }
            }

            // A repeatable, chipped slate surface lit from upper left. Layers of
            // interpolated grain keep the face quiet and the edge irregular.
            private static readonly byte[] Grain = MakeGrain();

            private static byte[] MakeGrain()
            {
                var data = new byte[Size * Size];
                new Random(190).NextBytes(data);
                return data;
            }

            private static float Noise(float x, float y)
            {
                int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
                float u = x - i, v = y - j;
                static float At(int x, int y) => Grain[(x & 255) + (y & 255) * Size] / 255f - 0.5f;
                return (1-u) * ((1-v) * At(i,j) + v * At(i,j+1)) + u * ((1-v) * At(i+1,j) + v * At(i+1,j+1));
            }

            internal byte[] Shade()
            {
                var rgba = new byte[Size * Size * 4];
                for (int y = 2; y < Size - 2; y++)
                for (int x = 2; x < Size - 2; x++)
                {
                    float dx = x - 127.5f, dy = y - 127.5f;
                    float u = x + y * 0.65f, v = y - x * 0.7f;
                    float rock = Noise(u / 33, v / 26);
                    float chip = Noise(u / 11, v / 7);
                    float grit = Noise(u / 4, v / 2);
                    float dust = Noise(x,y);
                    float edge = 116 - 0.82f * (MathF.Abs(dx) + MathF.Abs(dy)) -
                        0.18f * MathF.Max(MathF.Abs(dx), MathF.Abs(dy)) + 19 * rock + 8 * chip + 3 * grit + dust;
                    edge = MathF.Min(edge, 109 - MathF.Max(MathF.Abs(dx + 1), MathF.Abs(dy - 1)) + 6 * chip + 2 * grit);
                    if (edge <= 0) continue;

                    float light = (-dx * 0.5f - dy * 0.9f) / 115;
                    float tint = rock * 24 + chip * 17 + grit * 14 + dust * 16 + light * 8;
                    var stone = new Vector3(37, 52, 56) + new Vector3(tint);
                    if (edge < 13 + 10 * chip)
                    {
                        float facet = 12 + 54 * light + 42 * chip + 24 * grit;
                        stone += new Vector3(facet + 14, facet + 4, facet - 7);
                    }
                    float vein = MathF.Abs(Noise(u / 27, v / 18) + 0.11f * chip + 0.03f * grit);
                    if (vein < 0.024f && edge < 44 - 34 * rock) stone *= 0.52f;
                    if (edge < 5) stone = new Vector3(102, 89, 65) + new Vector3(tint + 60 * light);
                    if (edge < 2) stone *= 0.23f;

                    var color = Vector3.Zero;
                    for (int sy = 0; sy < 2; sy++)
                    for (int sx = 0; sx < 2; sx++)
                    {
                        int pos = (2*y + sy) * Grid + (2*x + sx);
                        byte ink = _mask[pos];
                        if (ink == Cut)
                        {
                            bool shadow = _mask[pos - Grid*4 - 2] != Cut || _mask[pos - Grid*2 - 1] != Cut;
                            color += shadow ? stone * 0.32f : stone;
                            continue;
                        }

                        bool highlight = _mask[pos - 3*Grid - 2] != ink;
                        bool shade = _mask[pos + 3*Grid + 2] != ink;
                        float bevel = highlight ? 47 : shade ? -70 : 0;
                        var pigment = ink == Jade ? new Vector3(74, 229, 176) : new Vector3(241, 222, 185);
                        color += pigment + new Vector3(tint * 0.72f + bevel);
                    }
                    color = Vector3.Clamp(color / 4, Vector3.Zero, new Vector3(255));
                    int dst = ((Size - 1 - y) * Size + x) * 4;
                    rgba[dst] = (byte)color.X;
                    rgba[dst+1] = (byte)color.Y;
                    rgba[dst+2] = (byte)color.Z;
                    rgba[dst+3] = (byte)(255 * MathF.Min(edge, 1));
                }
                return rgba;
            }
        }
    }
}
