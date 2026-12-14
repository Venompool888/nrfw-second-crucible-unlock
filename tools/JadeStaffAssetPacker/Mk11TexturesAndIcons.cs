#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using NRFWJadeStaff;

namespace JadeStaffAssetPacker;

internal static class Mk11PngWriter
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : (c >> 1);
            t[n] = c;
        }
        return t;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFFu;
        foreach (byte b in data)
            c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    internal static byte[] EncodeRgba(byte[] rgba, int width, int height)
    {
        using var outMs = new MemoryStream();
        outMs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[0..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(outMs, "IHDR", ihdr);

        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            int stride = width * 4;
            var row = new byte[stride + 1];
            row[0] = 0;
            for (int y = 0; y < height; y++)
            {
                Buffer.BlockCopy(rgba, y * stride, row, 1, stride);
                zlib.Write(row, 0, row.Length);
            }
        }
        WriteChunk(outMs, "IDAT", idatMs.ToArray());
        WriteChunk(outMs, "IEND", ReadOnlySpan<byte>.Empty);
        return outMs.ToArray();
    }

    internal static void WriteRgbaFile(string path, byte[] rgba, int width, int height)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, EncodeRgba(rgba, width, height));
    }

    private static void WriteChunk(Stream s, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBuf, data.Length);
        s.Write(lenBuf);

        var typeAndData = new byte[4 + data.Length];
        typeAndData[0] = (byte)type[0];
        typeAndData[1] = (byte)type[1];
        typeAndData[2] = (byte)type[2];
        typeAndData[3] = (byte)type[3];
        data.CopyTo(typeAndData.AsSpan(4));
        s.Write(typeAndData);

        uint crc = Crc32(typeAndData);
        BinaryPrimitives.WriteUInt32BigEndian(lenBuf, crc);
        s.Write(lenBuf);
    }
}

internal static class Mk11DdsDecoder
{
    internal static (byte[] rgba, int width, int height) LoadDds(string path)
    {
        byte[] raw = File.ReadAllBytes(path);
        if (raw.Length < 128 || BitConverter.ToUInt32(raw, 0) != 0x20534444u)
            throw new InvalidDataException("Invalid DDS header: " + Path.GetFileName(path));

        int height = BitConverter.ToInt32(raw, 12);
        int width = BitConverter.ToInt32(raw, 16);
        string fourcc = Encoding.ASCII.GetString(raw, 84, 4);
        int dataOffset = 128;
        int dxgi = 0;
        if (fourcc == "DX10")
        {
            dxgi = BitConverter.ToInt32(raw, 128);
            dataOffset = 148;
        }

        byte[] payload = raw.AsSpan(dataOffset).ToArray();
        byte[] rgba = (fourcc, dxgi) switch
        {
            ("DX10", 71 or 72) or ("DXT1", _) => DecodeBc1(payload, width, height),
            ("DX10", 77 or 78) or ("DXT5", _) => DecodeBc3(payload, width, height),
            ("DX10", 80 or 81) or ("ATI1", _) => DecodeBc4(payload, width, height),
            ("DX10", 83 or 84) or ("ATI2", _) => DecodeBc5(payload, width, height),
            ("DX10", 98 or 99) => DecodeBc7(payload, width, height),
            ("DX10", 87) => DecodeBgra8(payload, width, height),
            ("DX10", 28 or 29) => payload.AsSpan(0, Math.Min(payload.Length, width * height * 4)).ToArray(),
            _ => throw new NotSupportedException($"Unsupported DDS format fourcc='{fourcc}' dxgi={dxgi} in {Path.GetFileName(path)}"),
        };
        return (rgba, width, height);
    }

    /// <summary>
    /// Reconstructs unit-length OpenGL (+Y) RGB tangent-space normals from MK11 DirectX (-Y) BC5 normal maps,
    /// replacing blank (0,0,0) UV margin texels with flat neutral normal (128,128,255).
    /// </summary>
    internal static byte[] ReconstructNormalRgb(byte[] rawNormalRgba, int width, int height)
    {
        int pxCount = width * height;
        var dst = new byte[pxCount * 4];
        long bSum = 0;
        int step = Math.Max(1, pxCount / 512);
        int samples = 0;
        for (int i = 0; i < pxCount; i += step) { bSum += rawNormalRgba[i * 4 + 2]; samples++; }
        double avgB = (double)bSum / Math.Max(1, samples);
        bool rebuildZ = avgB < 30 || avgB > 250;

        for (int i = 0; i < pxCount; i++)
        {
            int o = i * 4;
            byte rx = rawNormalRgba[o + 0];
            byte ry = rawNormalRgba[o + 1];
            byte rz = rawNormalRgba[o + 2];
            if (rx == 0 && ry == 0 && rz == 0)
            {
                dst[o + 0] = 128;
                dst[o + 1] = 128;
                dst[o + 2] = 255;
                dst[o + 3] = 255;
                continue;
            }

            // Flip DirectX (-Y) to Unity OpenGL (+Y)
            byte gy = (byte)(255 - ry);
            dst[o + 0] = rx;
            dst[o + 1] = gy;
            if (rebuildZ)
            {
                float nx = rx / 127.5f - 1.0f;
                float ny = gy / 127.5f - 1.0f;
                float zSq = Math.Max(0f, 1f - nx * nx - ny * ny);
                dst[o + 2] = (byte)Math.Clamp((int)Math.Round((MathF.Sqrt(zSq) * 0.5f + 0.5f) * 255f), 0, 255);
            }
            else
            {
                dst[o + 2] = rz;
            }
            dst[o + 3] = 255;
        }
        return dst;
    }

    /// <summary>
    /// Converts unit-length OpenGL (+Y) RGB normals into Unity Desktop DXT5nm AG layout
    /// (R=255, G=Ny, B=255, A=Nx), which decodes accurately under both UnpackNormalAG and UnpackNormalmapRGorAG.
    /// </summary>
    internal static byte[] PackUnityDesktopNormalAg(byte[] openGlNormalRgb, int width, int height)
    {
        int pxCount = width * height;
        var dst = new byte[pxCount * 4];
        for (int i = 0; i < pxCount; i++)
        {
            int o = i * 4;
            byte nx = openGlNormalRgb[o + 0];
            byte ny = openGlNormalRgb[o + 1];
            dst[o + 0] = 255;
            dst[o + 1] = ny;
            dst[o + 2] = 255;
            dst[o + 3] = nx;
        }
        return dst;
    }

    internal static (byte[] rgba, int width, int height) DownsampleBox2x(byte[] src, int w, int h, bool renormalizeNormal = false)
    {
        int nw = Math.Max(1, w / 2);
        int nh = Math.Max(1, h / 2);
        var dst = new byte[nw * nh * 4];
        for (int y = 0; y < nh; y++)
        {
            int sy0 = y * 2, sy1 = Math.Min(h - 1, sy0 + 1);
            for (int x = 0; x < nw; x++)
            {
                int sx0 = x * 2, sx1 = Math.Min(w - 1, sx0 + 1);
                int o00 = (sy0 * w + sx0) * 4;
                int o10 = (sy0 * w + sx1) * 4;
                int o01 = (sy1 * w + sx0) * 4;
                int o11 = (sy1 * w + sx1) * 4;
                int di = (y * nw + x) * 4;
                if (renormalizeNormal)
                {
                    float nx = ((src[o00] + src[o10] + src[o01] + src[o11]) * 0.25f) / 127.5f - 1f;
                    float ny = ((src[o00 + 1] + src[o10 + 1] + src[o01 + 1] + src[o11 + 1]) * 0.25f) / 127.5f - 1f;
                    float nz = ((src[o00 + 2] + src[o10 + 2] + src[o01 + 2] + src[o11 + 2]) * 0.25f) / 127.5f - 1f;
                    float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (len > 1e-5f) { nx /= len; ny /= len; nz /= len; }
                    else { nx = 0f; ny = 0f; nz = 1f; }
                    dst[di + 0] = (byte)Math.Clamp((int)Math.Round((nx * 0.5f + 0.5f) * 255f), 0, 255);
                    dst[di + 1] = (byte)Math.Clamp((int)Math.Round((ny * 0.5f + 0.5f) * 255f), 0, 255);
                    dst[di + 2] = (byte)Math.Clamp((int)Math.Round((nz * 0.5f + 0.5f) * 255f), 0, 255);
                    dst[di + 3] = 255;
                }
                else
                {
                    for (int c = 0; c < 4; c++)
                        dst[di + c] = (byte)((src[o00 + c] + src[o10 + c] + src[o01 + c] + src[o11 + c] + 2) >> 2);
                }
            }
        }
        return (dst, nw, nh);
    }

    private static byte[] DecodeBgra8(byte[] src, int width, int height)
    {
        var dst = new byte[width * height * 4];
        int n = Math.Min(width * height, src.Length / 4);
        for (int i = 0; i < n; i++)
        {
            dst[i * 4 + 0] = src[i * 4 + 2];
            dst[i * 4 + 1] = src[i * 4 + 1];
            dst[i * 4 + 2] = src[i * 4 + 0];
            dst[i * 4 + 3] = src[i * 4 + 3];
        }
        return dst;
    }

    private static byte[] DecodeBc1(byte[] src, int width, int height)
    {
        var dst = new byte[width * height * 4];
        int bw = Math.Max(1, (width + 3) / 4);
        int bh = Math.Max(1, (height + 3) / 4);
        Span<byte> colors = stackalloc byte[16];
        for (int by = 0; by < bh; by++)
        {
            for (int bx = 0; bx < bw; bx++)
            {
                int off = (by * bw + bx) * 8;
                if (off + 8 > src.Length) break;
                ushort c0 = BitConverter.ToUInt16(src, off);
                ushort c1 = BitConverter.ToUInt16(src, off + 2);
                uint lut = BitConverter.ToUInt32(src, off + 4);
                Rgb565(c0, colors[0..4]);
                Rgb565(c1, colors[4..8]);
                if (c0 > c1)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        colors[8 + c] = (byte)((2 * colors[c] + colors[4 + c]) / 3);
                        colors[12 + c] = (byte)((colors[c] + 2 * colors[4 + c]) / 3);
                    }
                    colors[11] = 255; colors[15] = 255;
                }
                else
                {
                    for (int c = 0; c < 3; c++)
                    {
                        colors[8 + c] = (byte)((colors[c] + colors[4 + c]) / 2);
                        colors[12 + c] = 0;
                    }
                    colors[11] = 255; colors[15] = 0;
                }
                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py; if (y >= height) continue;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px; if (x >= width) continue;
                        int ci = (int)((lut >> ((py * 4 + px) * 2)) & 3) * 4;
                        int di = (y * width + x) * 4;
                        dst[di] = colors[ci]; dst[di + 1] = colors[ci + 1]; dst[di + 2] = colors[ci + 2]; dst[di + 3] = colors[ci + 3];
                    }
                }
            }
        }
        return dst;
    }

    private static byte[] DecodeBc3(byte[] src, int width, int height)
    {
        var dst = new byte[width * height * 4];
        int bw = Math.Max(1, (width + 3) / 4);
        int bh = Math.Max(1, (height + 3) / 4);
        Span<byte> colors = stackalloc byte[16];
        Span<byte> alphas = stackalloc byte[8];
        for (int by = 0; by < bh; by++)
        {
            for (int bx = 0; bx < bw; bx++)
            {
                int off = (by * bw + bx) * 16;
                if (off + 16 > src.Length) break;
                DecodeAlphaBlock(src, off, alphas);
                ulong aLut = BitConverter.ToUInt64(src, off) >> 16;
                ushort c0 = BitConverter.ToUInt16(src, off + 8);
                ushort c1 = BitConverter.ToUInt16(src, off + 10);
                uint lut = BitConverter.ToUInt32(src, off + 12);
                Rgb565(c0, colors[0..4]);
                Rgb565(c1, colors[4..8]);
                for (int c = 0; c < 3; c++)
                {
                    colors[8 + c] = (byte)((2 * colors[c] + colors[4 + c]) / 3);
                    colors[12 + c] = (byte)((colors[c] + 2 * colors[4 + c]) / 3);
                }
                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py; if (y >= height) continue;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px; if (x >= width) continue;
                        int p = py * 4 + px;
                        int ci = (int)((lut >> (p * 2)) & 3) * 4;
                        byte a = alphas[(int)((aLut >> (p * 3)) & 7)];
                        int di = (y * width + x) * 4;
                        dst[di] = colors[ci]; dst[di + 1] = colors[ci + 1]; dst[di + 2] = colors[ci + 2]; dst[di + 3] = a;
                    }
                }
            }
        }
        return dst;
    }

    private static byte[] DecodeBc4(byte[] src, int width, int height)
    {
        var dst = new byte[width * height * 4];
        int bw = Math.Max(1, (width + 3) / 4);
        int bh = Math.Max(1, (height + 3) / 4);
        Span<byte> reds = stackalloc byte[8];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int off = (by * bw + bx) * 8;
                if (off + 8 > src.Length) break;
                DecodeAlphaBlock(src, off, reds);
                ulong lut = BitConverter.ToUInt64(src, off) >> 16;
                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py; if (y >= height) continue;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px; if (x >= width) continue;
                        byte r = reds[(int)((lut >> ((py * 4 + px) * 3)) & 7)];
                        int di = (y * width + x) * 4;
                        dst[di] = r; dst[di + 1] = r; dst[di + 2] = r; dst[di + 3] = 255;
                    }
                }
            }
        return dst;
    }

    private static byte[] DecodeBc5(byte[] src, int width, int height)
    {
        var dst = new byte[width * height * 4];
        int bw = Math.Max(1, (width + 3) / 4);
        int bh = Math.Max(1, (height + 3) / 4);
        Span<byte> rVals = stackalloc byte[8];
        Span<byte> gVals = stackalloc byte[8];
        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int off = (by * bw + bx) * 16;
                if (off + 16 > src.Length) break;
                DecodeAlphaBlock(src, off, rVals);
                ulong rLut = BitConverter.ToUInt64(src, off) >> 16;
                DecodeAlphaBlock(src, off + 8, gVals);
                ulong gLut = BitConverter.ToUInt64(src, off + 8) >> 16;
                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py; if (y >= height) continue;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px; if (x >= width) continue;
                        int p = py * 4 + px;
                        byte r = rVals[(int)((rLut >> (p * 3)) & 7)];
                        byte g = gVals[(int)((gLut >> (p * 3)) & 7)];
                        float nx = r / 127.5f - 1f, ny = g / 127.5f - 1f;
                        byte b = (byte)Math.Clamp((int)Math.Round((MathF.Sqrt(Math.Max(0f, 1f - nx * nx - ny * ny)) * 0.5f + 0.5f) * 255f), 0, 255);
                        int di = (y * width + x) * 4;
                        dst[di] = r; dst[di + 1] = g; dst[di + 2] = b; dst[di + 3] = 255;
                    }
                }
            }
        return dst;
    }

    private static void DecodeAlphaBlock(byte[] src, int off, Span<byte> lut)
    {
        byte a0 = src[off], a1 = src[off + 1];
        lut[0] = a0; lut[1] = a1;
        if (a0 > a1)
        {
            for (int i = 1; i <= 6; i++) lut[1 + i] = (byte)(((7 - i) * a0 + i * a1) / 7);
        }
        else
        {
            for (int i = 1; i <= 4; i++) lut[1 + i] = (byte)(((5 - i) * a0 + i * a1) / 5);
            lut[6] = 0; lut[7] = 255;
        }
    }

    private static void Rgb565(ushort c, Span<byte> rgba)
    {
        int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
        rgba[0] = (byte)((r << 3) | (r >> 2));
        rgba[1] = (byte)((g << 2) | (g >> 4));
        rgba[2] = (byte)((b << 3) | (b >> 2));
        rgba[3] = 255;
    }

    private struct Bc7ModeInfo
    {
        public int NumSubsets, PartitionBits, RotationBits, IndexSelectionBits, ColorBits, AlphaBits, EndpointPBits, SharedPBits, IndexBits, IndexBits2;
    }

    private static readonly Bc7ModeInfo[] Bc7Modes =
    {
        new() { NumSubsets=3, PartitionBits=4, RotationBits=0, IndexSelectionBits=0, ColorBits=4, AlphaBits=0, EndpointPBits=1, SharedPBits=0, IndexBits=3, IndexBits2=0 },
        new() { NumSubsets=2, PartitionBits=6, RotationBits=0, IndexSelectionBits=0, ColorBits=6, AlphaBits=0, EndpointPBits=0, SharedPBits=1, IndexBits=3, IndexBits2=0 },
        new() { NumSubsets=3, PartitionBits=6, RotationBits=0, IndexSelectionBits=0, ColorBits=5, AlphaBits=0, EndpointPBits=0, SharedPBits=0, IndexBits=2, IndexBits2=0 },
        new() { NumSubsets=2, PartitionBits=6, RotationBits=0, IndexSelectionBits=0, ColorBits=7, AlphaBits=0, EndpointPBits=1, SharedPBits=0, IndexBits=2, IndexBits2=0 },
        new() { NumSubsets=1, PartitionBits=0, RotationBits=2, IndexSelectionBits=1, ColorBits=5, AlphaBits=6, EndpointPBits=0, SharedPBits=0, IndexBits=2, IndexBits2=3 },
        new() { NumSubsets=1, PartitionBits=0, RotationBits=2, IndexSelectionBits=0, ColorBits=7, AlphaBits=8, EndpointPBits=0, SharedPBits=0, IndexBits=2, IndexBits2=2 },
        new() { NumSubsets=1, PartitionBits=0, RotationBits=0, IndexSelectionBits=0, ColorBits=7, AlphaBits=7, EndpointPBits=1, SharedPBits=0, IndexBits=4, IndexBits2=0 },
        new() { NumSubsets=2, PartitionBits=6, RotationBits=0, IndexSelectionBits=0, ColorBits=5, AlphaBits=5, EndpointPBits=1, SharedPBits=0, IndexBits=2, IndexBits2=0 },
    };

    private static readonly int[] Weights2 = { 0, 21, 43, 64 };
    private static readonly int[] Weights3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
    private static readonly int[] Weights4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

    private static readonly byte[,] Partitions2 = {
        {0,0,1,1,0,0,1,1,0,0,1,1,0,0,1,1},{0,0,0,1,0,0,0,1,0,0,0,1,0,0,0,1},
        {0,1,1,1,0,1,1,1,0,1,1,1,0,1,1,1},{0,0,0,1,0,0,1,1,0,0,1,1,0,1,1,1},
        {0,0,0,0,0,0,0,1,0,0,0,1,0,0,1,1},{0,0,1,1,0,1,1,1,0,1,1,1,1,1,1,1},
        {0,0,0,1,0,0,1,1,0,1,1,1,1,1,1,1},{0,0,0,0,0,0,0,1,0,0,1,1,0,1,1,1},
        {0,0,0,0,0,0,0,0,0,0,0,1,0,0,1,1},{0,0,1,1,0,1,1,1,1,1,1,1,1,1,1,1},
        {0,0,0,0,0,0,0,1,0,1,1,1,1,1,1,1},{0,0,0,0,0,0,0,0,0,0,0,1,0,1,1,1},
        {0,0,0,1,0,1,1,1,1,1,1,1,1,1,1,1},{0,0,0,0,0,0,0,0,1,1,1,1,1,1,1,1},
        {0,0,0,0,1,1,1,1,1,1,1,1,1,1,1,1},{0,0,0,0,0,0,0,0,0,0,0,0,1,1,1,1},
        {0,0,0,0,1,0,0,0,1,1,1,0,1,1,1,1},{0,1,1,1,0,0,0,1,0,0,0,0,0,0,0,0},
        {0,0,0,0,0,0,0,0,1,0,0,0,1,1,1,0},{0,1,1,1,0,0,1,1,0,0,0,1,0,0,0,0},
        {0,0,1,1,0,0,0,1,0,0,0,0,0,0,0,0},{0,0,0,0,1,0,0,0,1,1,0,0,1,1,1,0},
        {0,0,0,0,0,0,0,0,1,0,0,0,1,1,0,0},{0,1,1,1,0,0,1,1,0,0,1,1,0,0,0,1},
        {0,0,1,1,0,0,0,1,0,0,0,1,0,0,0,0},{0,0,0,0,1,0,0,0,1,0,0,0,1,1,0,0},
        {0,1,1,0,0,1,1,0,0,1,1,0,0,1,1,0},{0,0,1,1,0,1,1,0,0,1,1,0,1,1,0,0},
        {0,0,0,1,0,1,1,1,1,1,1,0,1,0,0,0},{0,0,0,0,1,1,1,1,1,1,1,1,0,0,0,0},
        {0,1,1,1,0,0,0,1,1,0,0,0,1,1,1,0},{0,0,1,1,1,0,0,1,1,0,0,1,1,1,0,0},
        {0,1,0,1,0,1,0,1,0,1,0,1,0,1,0,1},{0,0,0,0,1,1,1,1,0,0,0,0,1,1,1,1},
        {0,1,0,1,1,0,1,0,0,1,0,1,1,0,1,0},{0,0,1,1,0,0,1,1,1,1,0,0,1,1,0,0},
        {0,0,1,1,1,1,0,0,0,0,1,1,1,1,0,0},{0,1,0,1,0,1,0,1,1,0,1,0,1,0,1,0},
        {0,1,1,0,1,0,0,1,0,1,1,0,1,0,0,1},{0,1,0,1,1,0,1,0,1,0,1,0,0,1,0,1},
        {0,1,1,1,0,0,1,1,1,1,0,0,1,1,1,0},{0,0,0,1,0,0,1,1,1,1,0,0,1,0,0,0},
        {0,0,1,1,0,0,1,0,0,1,0,0,1,1,0,0},{0,0,1,1,1,0,1,1,1,1,0,1,1,1,0,0},
        {0,1,1,0,1,0,0,1,1,0,0,1,0,1,1,0},{0,0,1,1,1,1,0,0,1,1,0,0,0,0,1,1},
        {0,1,1,0,0,1,1,0,1,0,0,1,1,0,0,1},{0,0,0,0,0,1,1,0,0,1,1,0,0,0,0,0},
        {0,1,0,0,1,1,1,0,0,1,0,0,0,0,0,0},{0,0,1,0,0,1,1,1,0,0,1,0,0,0,0,0},
        {0,0,0,0,0,0,1,0,0,1,1,1,0,0,1,0},{0,0,0,0,0,1,0,0,1,1,1,0,0,1,0,0},
        {0,1,1,0,1,1,0,0,1,0,0,1,0,0,1,1},{0,0,1,1,0,1,1,0,1,1,0,0,1,0,0,1},
        {0,1,1,0,0,0,1,1,1,0,0,1,1,1,0,0},{0,0,1,1,1,0,0,1,1,1,0,0,0,1,1,0},
        {0,1,1,0,1,1,0,0,1,1,0,0,1,0,0,1},{0,1,1,0,0,0,1,1,0,0,1,1,1,0,0,1},
        {0,1,1,1,1,1,1,0,1,0,0,0,0,0,0,1},{0,0,0,1,1,0,0,0,1,1,1,0,0,1,1,1},
        {0,0,0,0,1,1,1,1,0,0,1,1,0,0,1,1},{0,0,1,1,0,0,1,1,1,1,1,1,0,0,0,0},
        {0,0,1,0,0,0,1,0,1,1,1,0,1,1,1,0},{0,1,0,0,0,1,0,0,0,1,1,1,0,1,1,1}
    };

    private static readonly byte[,] Partitions3 = {
        {0,0,1,1,0,0,1,1,0,2,2,1,2,2,2,2},{0,0,0,1,0,0,1,1,2,2,1,1,2,2,2,1},
        {0,0,0,0,2,0,0,1,2,2,1,1,2,2,1,1},{0,2,2,2,0,0,2,2,0,0,1,1,0,1,1,1},
        {0,0,0,0,0,0,0,0,1,1,2,2,1,1,2,2},{0,0,1,1,0,0,1,1,0,0,2,2,0,0,2,2},
        {0,0,2,2,0,0,2,2,1,1,1,1,1,1,1,1},{0,0,1,1,0,0,1,1,2,2,1,1,2,2,1,1},
        {0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2},{0,0,0,0,1,1,1,1,1,1,1,1,2,2,2,2},
        {0,0,0,0,1,1,1,1,2,2,2,2,2,2,2,2},{0,0,1,2,0,0,1,2,0,0,1,2,0,0,1,2},
        {0,1,1,2,0,1,1,2,0,1,1,2,0,1,1,2},{0,1,2,2,0,1,2,2,0,1,2,2,0,1,2,2},
        {0,0,1,1,0,1,1,2,1,1,2,2,1,2,2,2},{0,0,1,1,2,0,0,1,2,2,0,0,2,2,2,0},
        {0,0,0,1,0,0,1,1,0,1,1,2,1,1,2,2},{0,1,1,1,0,0,1,1,2,0,0,1,2,2,0,0},
        {0,0,0,0,1,1,2,2,1,1,2,2,1,1,2,2},{0,0,2,2,0,0,2,2,0,0,2,2,1,1,1,1},
        {0,1,1,1,0,1,1,1,0,2,2,2,0,2,2,2},{0,0,0,1,0,0,0,1,2,2,2,1,2,2,2,1},
        {0,0,0,0,0,0,1,1,0,1,2,2,0,1,2,2},{0,0,0,0,1,1,0,0,2,2,1,0,2,2,1,0},
        {0,1,2,2,0,1,2,2,0,0,1,1,0,0,0,0},{0,0,1,2,0,0,1,2,1,1,2,2,2,2,2,2},
        {0,1,1,0,1,2,2,1,1,2,2,1,0,1,1,0},{0,0,0,0,0,1,1,0,1,2,2,1,1,2,2,1},
        {0,0,2,2,1,1,0,2,1,1,0,2,0,0,2,2},{0,1,1,0,0,1,1,0,2,0,0,2,2,2,2,2},
        {0,0,1,1,0,1,2,2,0,1,2,2,0,0,1,1},{0,0,0,0,2,0,0,0,2,2,1,1,2,2,2,1},
        {0,0,0,0,0,0,0,2,1,1,2,2,1,2,2,2},{0,2,2,2,0,0,2,2,0,0,1,2,0,0,1,1},
        {0,0,1,1,0,0,1,2,0,0,2,2,0,2,2,2},{0,1,2,0,0,1,2,0,0,1,2,0,0,1,2,0},
        {0,0,0,0,1,1,1,1,2,2,2,2,0,0,0,0},{0,1,2,0,1,2,0,1,2,0,1,2,0,1,2,0},
        {0,1,2,0,2,0,1,2,1,2,0,1,0,1,2,0},{0,0,1,1,2,2,0,0,1,1,2,2,0,0,1,1},
        {0,0,1,1,1,1,2,2,2,2,0,0,0,0,1,1},{0,1,0,1,0,1,0,1,2,2,2,2,2,2,2,2},
        {0,0,0,0,0,0,0,0,2,1,2,1,2,1,2,1},{0,0,2,2,1,1,2,2,0,0,2,2,1,1,2,2},
        {0,0,2,2,0,0,1,1,0,0,2,2,0,0,1,1},{0,2,2,0,1,2,2,1,0,2,2,0,1,2,2,1},
        {0,1,0,1,2,2,2,2,2,2,2,2,0,1,0,1},{0,0,0,0,2,1,2,1,2,1,2,1,2,1,2,1},
        {0,1,0,1,0,1,0,1,0,1,0,1,2,2,2,2},{0,2,2,2,0,1,1,1,0,2,2,2,0,1,1,1},
        {0,0,0,2,1,1,1,2,0,0,0,2,1,1,1,2},{0,0,0,0,2,1,1,2,2,1,1,2,2,1,1,2},
        {0,2,2,2,0,1,1,1,0,1,1,1,0,2,2,2},{0,0,0,2,1,1,1,2,1,1,1,2,0,0,0,2},
        {0,1,1,0,0,1,1,0,0,1,1,0,2,2,2,2},{0,0,0,0,0,0,0,0,2,1,1,2,2,1,1,2},
        {0,1,1,0,0,1,1,0,2,2,2,2,2,2,2,2},{0,0,2,2,0,0,1,1,0,0,1,1,0,0,2,2},
        {0,0,2,2,1,1,2,2,1,1,2,2,0,0,2,2},{0,0,0,0,0,0,0,0,0,0,0,0,2,1,1,2},
        {0,0,0,2,0,0,0,1,0,0,0,2,0,0,0,1},{0,2,2,2,1,2,2,2,0,2,2,2,1,2,2,2},
        {0,1,0,1,2,2,2,2,2,2,2,2,2,2,2,2},{0,1,1,1,2,0,1,1,2,2,0,1,2,2,2,0}
    };

    private static readonly byte[] Anchor2 = {
        15,15,15,15,15,15,15,15,15,15,15,15,15,15,15,15,15,2,8,2,2,8,8,15,2,8,2,2,8,8,2,2,
        15,15,6,8,2,8,15,15,2,8,2,2,2,15,15,6,6,2,6,8,15,15,2,2,15,15,15,15,15,2,2,15
    };
    private static readonly byte[] Anchor3A = {
        3,3,15,15,8,3,15,15,8,8,6,6,6,5,3,3,3,3,8,15,3,3,6,10,5,8,8,6,8,5,15,15,
        8,15,3,5,6,10,8,15,15,3,15,5,15,15,15,15,3,15,5,5,5,8,5,10,5,10,8,13,15,12,3,3
    };
    private static readonly byte[] Anchor3B = {
        15,8,8,3,15,15,3,8,15,15,15,15,15,15,15,8,15,8,15,3,15,8,15,8,3,15,6,10,15,15,10,8,
        15,3,15,10,10,8,9,10,6,15,8,15,3,6,6,8,15,3,15,15,15,15,15,15,15,15,15,15,3,15,15,8
    };

    private static byte[] DecodeBc7(byte[] src, int width, int height)
    {
        var dst = new byte[width * height * 4];
        int bw = Math.Max(1, (width + 3) / 4);
        int bh = Math.Max(1, (height + 3) / 4);
        Span<int> r = stackalloc int[6], g = stackalloc int[6], b = stackalloc int[6], a = stackalloc int[6];
        Span<int> colorIdx = stackalloc int[16], alphaIdx = stackalloc int[16];

        for (int by = 0; by < bh; by++)
            for (int bx = 0; bx < bw; bx++)
            {
                int off = (by * bw + bx) * 16;
                if (off + 16 > src.Length) break;
                ulong lo = BitConverter.ToUInt64(src, off);
                ulong hi = BitConverter.ToUInt64(src, off + 8);
                int bitPos = 0;
                int ReadBits(int count)
                {
                    if (count == 0) return 0;
                    int val;
                    if (bitPos + count <= 64) val = (int)((lo >> bitPos) & ((1UL << count) - 1));
                    else if (bitPos >= 64) val = (int)((hi >> (bitPos - 64)) & ((1UL << count) - 1));
                    else { int first = 64 - bitPos; val = (int)((lo >> bitPos) | ((hi & ((1UL << (count - first)) - 1)) << first)); }
                    bitPos += count;
                    return val;
                }

                int mode = 0;
                while (mode < 8 && ReadBits(1) == 0) mode++;
                if (mode >= 8) continue;

                ref readonly var mi = ref Bc7Modes[mode];
                int partition = ReadBits(mi.PartitionBits);
                int rotation = ReadBits(mi.RotationBits);
                int indexSel = ReadBits(mi.IndexSelectionBits);

                int numEp = mi.NumSubsets * 2;
                for (int i = 0; i < numEp; i++) r[i] = ReadBits(mi.ColorBits);
                for (int i = 0; i < numEp; i++) g[i] = ReadBits(mi.ColorBits);
                for (int i = 0; i < numEp; i++) b[i] = ReadBits(mi.ColorBits);
                if (mi.AlphaBits > 0) for (int i = 0; i < numEp; i++) a[i] = ReadBits(mi.AlphaBits);
                else for (int i = 0; i < numEp; i++) a[i] = 255;

                if (mi.EndpointPBits > 0)
                    for (int i = 0; i < numEp; i++)
                    {
                        int p = ReadBits(1);
                        r[i] = (r[i] << 1) | p; g[i] = (g[i] << 1) | p; b[i] = (b[i] << 1) | p;
                        if (mi.AlphaBits > 0) a[i] = (a[i] << 1) | p;
                    }
                else if (mi.SharedPBits > 0)
                    for (int s = 0; s < mi.NumSubsets; s++)
                    {
                        int p = ReadBits(1);
                        for (int k = 0; k < 2; k++)
                        {
                            int i = s * 2 + k;
                            r[i] = (r[i] << 1) | p; g[i] = (g[i] << 1) | p; b[i] = (b[i] << 1) | p;
                        }
                    }

                int cb = mi.ColorBits + mi.EndpointPBits + mi.SharedPBits;
                int ab = mi.AlphaBits + (mi.AlphaBits > 0 ? mi.EndpointPBits : 0);
                for (int i = 0; i < numEp; i++)
                {
                    r[i] = Unq(r[i], cb); g[i] = Unq(g[i], cb); b[i] = Unq(b[i], cb);
                    if (mi.AlphaBits > 0) a[i] = Unq(a[i], ab);
                }

                for (int p = 0; p < 16; p++)
                {
                    bool isAnchor = p == 0 || (mi.NumSubsets == 2 && p == Anchor2[partition]) ||
                                    (mi.NumSubsets == 3 && (p == Anchor3A[partition] || p == Anchor3B[partition]));
                    colorIdx[p] = ReadBits(mi.IndexBits - (isAnchor ? 1 : 0));
                }
                if (mi.IndexBits2 > 0)
                    for (int p = 0; p < 16; p++) alphaIdx[p] = ReadBits(mi.IndexBits2 - (p == 0 ? 1 : 0));

                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py; if (y >= height) continue;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px; if (x >= width) continue;
                        int p = py * 4 + px;
                        int s = mi.NumSubsets switch { 2 => Partitions2[partition, p], 3 => Partitions3[partition, p], _ => 0 };
                        int e0 = s * 2, e1 = e0 + 1;
                        int cIdx = indexSel != 0 ? alphaIdx[p] : colorIdx[p];
                        int cBits = indexSel != 0 ? mi.IndexBits2 : mi.IndexBits;
                        int cw = InterpW(cIdx, cBits);
                        int pr = Interp(r[e0], r[e1], cw), pg = Interp(g[e0], g[e1], cw), pb = Interp(b[e0], b[e1], cw);
                        int pa = mi.AlphaBits == 0 ? 255 : mi.IndexBits2 > 0
                            ? Interp(a[e0], a[e1], InterpW(indexSel != 0 ? colorIdx[p] : alphaIdx[p], indexSel != 0 ? mi.IndexBits : mi.IndexBits2))
                            : Interp(a[e0], a[e1], cw);
                        switch (rotation)
                        {
                            case 1: (pr, pa) = (pa, pr); break;
                            case 2: (pg, pa) = (pa, pg); break;
                            case 3: (pb, pa) = (pa, pb); break;
                        }
                        int di = (y * width + x) * 4;
                        dst[di] = (byte)pr; dst[di + 1] = (byte)pg; dst[di + 2] = (byte)pb; dst[di + 3] = (byte)pa;
                    }
                }
            }
        return dst;
    }

    private static int Unq(int v, int bits) => bits >= 8 ? v : (v << (8 - bits)) | (v >> (2 * bits - 8));
    private static int InterpW(int idx, int bits) => bits switch { 2 => Weights2[idx], 3 => Weights3[idx], 4 => Weights4[idx], _ => 0 };
    private static int Interp(int e0, int e1, int w) => ((64 - w) * e0 + w * e1 + 32) >> 6;
}

internal sealed record BakedSurfaceTextures(
    byte[] BaseColorRgba,
    byte[] NormalRgba,
    byte[] EmissiveRgba,
    byte[] MetallicRoughnessRgba,
    int Width,
    int Height,
    string EmissiveTintHex,
    float EmissiveIntensity);

internal sealed record SurfaceMaterialEntry(
    string Name,
    string Parent,
    int Row,
    string? ColorDds,
    string? NormalDds,
    string? IdDds,
    string? ToneDds,
    string? RmaDds);

internal sealed class Mk11SurfaceIndex
{
    public byte[] WeaponPaletteRowRgba { get; } // 256 * 4 RGBA (row 1 of JAD_001_CPA)
    public Dictionary<string, List<SurfaceMaterialEntry>> Meshes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Mk11SurfaceIndex(string indexJsonPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(indexJsonPath));
        var root = doc.RootElement;

        string b64 = root.GetProperty("palettes").GetProperty("JAD_SKIN_A")[0].GetProperty("data").GetString()
            ?? throw new InvalidDataException("Missing JAD_SKIN_A palette data in surfaces/JAD/index.json.");
        byte[] pal = Convert.FromBase64String(b64);
        if (pal.Length < 256 * 2 * 4)
            throw new InvalidDataException("Unexpected palette byte size: " + pal.Length);
        WeaponPaletteRowRgba = new byte[256 * 4];
        Buffer.BlockCopy(pal, 256 * 4, WeaponPaletteRowRgba, 0, 256 * 4);

        foreach (var meshProp in root.GetProperty("meshes").EnumerateObject())
        {
            var list = new List<SurfaceMaterialEntry>();
            foreach (var matEl in meshProp.Value.EnumerateArray())
            {
                string name = matEl.GetProperty("name").GetString() ?? "";
                string parent = matEl.TryGetProperty("parent", out var pe) ? (pe.GetString() ?? "") : "";
                int row = matEl.TryGetProperty("row", out var re) ? re.GetInt32() : 1;
                string? col = null, norm = null, id = null, tone = null, rma = null;
                if (matEl.TryGetProperty("maps", out var maps))
                {
                    if (maps.TryGetProperty("color", out var e)) col = e.GetString();
                    if (maps.TryGetProperty("normal", out var e2)) norm = e2.GetString();
                    if (maps.TryGetProperty("id", out var e3)) id = e3.GetString();
                    if (maps.TryGetProperty("tone", out var e4)) tone = e4.GetString();
                    if (maps.TryGetProperty("rma", out var e5)) rma = e5.GetString();
                }
                list.Add(new SurfaceMaterialEntry(name, parent, row, col, norm, id, tone, rma));
            }
            Meshes[meshProp.Name] = list;
        }
    }

    internal BakedSurfaceTextures BakeMaterial(string surfacesRoot, SurfaceMaterialEntry entry, int maxResolution, bool boostEmissive)
    {
        var (colRgba, w, h) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.ColorDds!));
        var (rawNorm, nw, nh) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.NormalDds!));
        var (idRgba, iw, ih) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.IdDds!));
        var (toneRgba, tw, th) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.ToneDds!));
        var (rmaRgba, rw, rh) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.RmaDds!));

        int pxCount = w * h;
        var baseOut = new byte[pxCount * 4];
        var emisOut = new byte[pxCount * 4];
        var mrOut = new byte[pxCount * 4];
        byte[] normOut = Mk11DdsDecoder.ReconstructNormalRgb(rawNorm, nw, nh);

        // First pass: find actual peak emissive mask in RMA.R so dim MK11 mask ranges (~0.40) normalize cleanly to target emerald peak.
        float maxEmisMask = 0f;
        for (int i = 0; i < pxCount; i++)
        {
            int o = i * 4;
            int rmO = (rw == w && rh == h) ? o : (((i / w) * rh / h) * rw + ((i % w) * rw / w)) * 4;
            float m = rmaRgba[rmO + 0] / 255f;
            if (m > maxEmisMask) maxEmisMask = m;
        }
        float invEmisScale = 1f / MathF.Max(maxEmisMask, 0.25f);

        // Vivid emerald emissive target (classic peak G~195, emissive peak G~245) for crisp isometric readability.
        float emisPeakR = boostEmissive ? 0.22f : 0.14f;
        float emisPeakG = boostEmissive ? 0.96f : 0.77f;
        float emisPeakB = boostEmissive ? 0.53f : 0.41f;
        bool hasEmissive = entry.Parent.Contains("Emissive", StringComparison.OrdinalIgnoreCase) ||
                           entry.Parent.Contains("Staff", StringComparison.OrdinalIgnoreCase) ||
                           entry.Name.Contains("Emissive", StringComparison.OrdinalIgnoreCase) ||
                           boostEmissive;

        for (int i = 0; i < pxCount; i++)
        {
            int o = i * 4;
            int idO = (iw == w && ih == h) ? o : (((i / w) * ih / h) * iw + ((i % w) * iw / w)) * 4;
            int tnO = (tw == w && th == h) ? o : (((i / w) * th / h) * tw + ((i % w) * tw / w)) * 4;
            int rmO = (rw == w && rh == h) ? o : (((i / w) * rh / h) * rw + ((i % w) * rw / w)) * 4;
            int nmO = (nw == w && nh == h) ? o : (((i / w) * nh / h) * nw + ((i % w) * nw / w)) * 4;

            float colR = SrgbToLinear(colRgba[o + 0] / 255f);
            float colG = SrgbToLinear(colRgba[o + 1] / 255f);
            float colB = SrgbToLinear(colRgba[o + 2] / 255f);

            int band = Math.Min((int)MathF.Floor((idRgba[idO + 2] / 255f) * 16f), 15);
            float toneG = toneRgba[tnO + 1] / 255f;
            // MK11 tone DDS is 2-channel BC5 (B is always 0); never emit AO=0!
            float ao = toneRgba[tnO + 2] > 4 ? toneRgba[tnO + 2] / 255f : 0.92f;

            float outLinR, outLinG, outLinB;
            if (band == 0)
            {
                outLinR = colR; outLinG = colG; outLinB = colB;
            }
            else
            {
                int px = Math.Clamp((int)MathF.Floor(band * 16f + 0.5f + 15f * toneG), 0, 255);
                float dyeR = SrgbToLinear(WeaponPaletteRowRgba[px * 4 + 0] / 255f);
                float dyeG = SrgbToLinear(WeaponPaletteRowRgba[px * 4 + 1] / 255f);
                float dyeB = SrgbToLinear(WeaponPaletteRowRgba[px * 4 + 2] / 255f);
                outLinR = dyeR * Math.Clamp(colR / 0.21404f, 0.08f, 4.0f);
                outLinG = dyeG * Math.Clamp(colG / 0.21404f, 0.08f, 4.0f);
                outLinB = dyeB * Math.Clamp(colB / 0.21404f, 0.08f, 4.0f);
            }

            baseOut[o + 0] = ToByteSrgb(outLinR);
            baseOut[o + 1] = ToByteSrgb(outLinG);
            baseOut[o + 2] = ToByteSrgb(outLinB);
            baseOut[o + 3] = 255;

            float emisMask = rmaRgba[rmO + 0] / 255f;
            if (hasEmissive && emisMask > 0.02f)
            {
                float e = MathF.Pow(Math.Clamp(emisMask * invEmisScale, 0f, 1f), 0.78f);
                emisOut[o + 0] = (byte)Math.Clamp((int)Math.Round(emisPeakR * e * 255f), 0, 255);
                emisOut[o + 1] = (byte)Math.Clamp((int)Math.Round(emisPeakG * e * 255f), 0, 255);
                emisOut[o + 2] = (byte)Math.Clamp((int)Math.Round(emisPeakB * e * 255f), 0, 255);
                emisOut[o + 3] = 255;
            }
            else
            {
                emisOut[o + 3] = 255;
            }

            float metallic = Math.Clamp((rmaRgba[rmO + 1] / 255f) * 0.93f, 0f, 1f);
            float roughness = Math.Clamp(rawNorm[nmO + 3] / 255f, 0.23f, 0.94f);
            float smoothness = 1.0f - roughness;

            // R = Metallic, G = Roughness, B = AO (~0.92), A = Smoothness (1 - Roughness, matches Unity URP _MetallicGlossMap).
            mrOut[o + 0] = (byte)Math.Clamp((int)Math.Round(metallic * 255f), 0, 255);
            mrOut[o + 1] = (byte)Math.Clamp((int)Math.Round(roughness * 255f), 0, 255);
            mrOut[o + 2] = (byte)Math.Clamp((int)Math.Round(ao * 255f), 0, 255);
            mrOut[o + 3] = (byte)Math.Clamp((int)Math.Round(smoothness * 255f), 0, 255);
        }

        while (w > maxResolution || h > maxResolution)
        {
            (baseOut, _, _) = Mk11DdsDecoder.DownsampleBox2x(baseOut, w, h, false);
            (normOut, _, _) = Mk11DdsDecoder.DownsampleBox2x(normOut, w, h, true);
            (emisOut, _, _) = Mk11DdsDecoder.DownsampleBox2x(emisOut, w, h, false);
            (mrOut, w, h) = Mk11DdsDecoder.DownsampleBox2x(mrOut, w, h, false);
        }

        // Pack final OpenGL (+Y) normals into Unity Desktop DXT5nm AG layout (R=255, G=Ny, B=255, A=Nx).
        normOut = Mk11DdsDecoder.PackUnityDesktopNormalAg(normOut, w, h);

        return new BakedSurfaceTextures(
            baseOut, normOut, emisOut, mrOut, w, h,
            boostEmissive ? "#24eb77" : "#18c864",
            boostEmissive ? 2.2f : 1.15f);
    }

    private static float SrgbToLinear(float c) =>
        c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static byte ToByteSrgb(float lin)
    {
        lin = Math.Clamp(lin, 0f, 1f);
        float s = lin <= 0.0031308f ? lin * 12.92f : 1.055f * MathF.Pow(lin, 1f / 2.4f) - 0.055f;
        return (byte)Math.Clamp((int)Math.Round(s * 255f), 0, 255);
    }
}

internal static class JadeIconRenderer
{
    /// <summary>
    /// Software orthographic 2x-supersampled renderer generating crisp 256x256 transparent RGBA UI icons
    /// directly from the baked weapon .jmesh and BaseColor/Emissive textures.
    /// </summary>
    internal static byte[] RenderIcon(
        JadeMeshData mesh,
        Dictionary<string, BakedSurfaceTextures> texturesBySlot,
        bool isStaff,
        bool emissiveStyle)
    {
        const int ssSize = 512;
        var colorBuf = new float[ssSize * ssSize * 4];
        var depthBuf = new float[ssSize * ssSize];
        Array.Fill(depthBuf, float.NegativeInfinity);

        // Compute orthographic view matrix framing the mesh heroically
        Matrix4x4 rot;
        if (isStaff)
        {
            // Staff runs along Z (-0.975..+0.975): turn sideways to X, tilt 45° diagonal, add slight thickness perspective.
            rot = Matrix4x4.CreateRotationY(MathF.PI * 0.5f)
                * Matrix4x4.CreateRotationX(0.22f)
                * Matrix4x4.CreateRotationZ(-MathF.PI * 0.25f);
        }
        else
        {
            // Unfolded Glaive lies flat in XZ: pitch ~82° so the 3-blade star faces the camera directly.
            rot = Matrix4x4.CreateRotationY(0.35f)
                * Matrix4x4.CreateRotationX(MathF.PI * 0.46f);
        }

        int nv = mesh.Positions.Length;
        var pView = new Vector3[nv];
        var nView = new Vector3[nv];
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;

        for (int i = 0; i < nv; i++)
        {
            var p = new Vector3(mesh.Positions[i].X, mesh.Positions[i].Y, mesh.Positions[i].Z);
            var n = mesh.Normals != null
                ? new Vector3(mesh.Normals[i].X, mesh.Normals[i].Y, mesh.Normals[i].Z)
                : Vector3.UnitY;
            p = Vector3.Transform(p, rot);
            n = Vector3.Normalize(Vector3.TransformNormal(n, rot));
            pView[i] = p;
            nView[i] = n;
            if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
        }

        float cx = (minX + maxX) * 0.5f, cy = (minY + maxY) * 0.5f;
        float extent = MathF.Max(maxX - minX, maxY - minY);
        float margin = isStaff ? 0.84f : 0.80f;
        float scale = (ssSize * margin) / MathF.Max(extent, 1e-4f);
        // Slightly thicken staff silhouette for readability at small UI icon size.
        float thicken = isStaff ? 2.15f : 1.0f;

        Vector3 light1 = Vector3.Normalize(new Vector3(-0.45f, 0.65f, 0.75f));
        Vector3 light2 = Vector3.Normalize(new Vector3(0.55f, -0.35f, 0.45f));

        foreach (var sub in mesh.Submeshes)
        {
            texturesBySlot.TryGetValue(sub.MaterialSlot, out var tex);
            int[] idx = sub.Indices;
            for (int t = 0; t < idx.Length; t += 3)
            {
                int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
                Vector3 a = Project(pView[i0], cx, cy, scale, ssSize, isStaff, thicken);
                Vector3 b = Project(pView[i1], cx, cy, scale, ssSize, isStaff, thicken);
                Vector3 c = Project(pView[i2], cx, cy, scale, ssSize, isStaff, thicken);

                float area = Edge(a, b, c);
                if (MathF.Abs(area) < 1e-4f) continue;

                int x0 = Math.Clamp((int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))), 0, ssSize - 1);
                int x1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))), 0, ssSize - 1);
                int y0 = Math.Clamp((int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))), 0, ssSize - 1);
                int y1 = Math.Clamp((int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))), 0, ssSize - 1);
                float invArea = 1f / area;

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        var pt = new Vector3(x + 0.5f, y + 0.5f, 0f);
                        float w0 = Edge(b, c, pt) * invArea;
                        float w1 = Edge(c, a, pt) * invArea;
                        float w2 = Edge(a, b, pt) * invArea;
                        if (w0 < -1e-4f || w1 < -1e-4f || w2 < -1e-4f) continue;

                        float z = w0 * a.Z + w1 * b.Z + w2 * c.Z;
                        int pi = y * ssSize + x;
                        if (z <= depthBuf[pi]) continue;
                        depthBuf[pi] = z;

                        Vector3 n = Vector3.Normalize(nView[i0] * w0 + nView[i1] * w1 + nView[i2] * w2);
                        float ndl1 = MathF.Max(0f, MathF.Abs(Vector3.Dot(n, light1)));
                        float ndl2 = MathF.Max(0f, MathF.Abs(Vector3.Dot(n, light2)));
                        float rim = MathF.Pow(1f - MathF.Abs(n.Z), 2.2f);
                        float diff = 0.28f + 0.72f * ndl1 + 0.25f * ndl2;

                        float ar = 0.35f, ag = 0.55f, ab = 0.42f;
                        float er = 0f, eg = 0f, eb = 0f;
                        if (tex != null && mesh.Uv0 != null)
                        {
                            float u = mesh.Uv0[i0].X * w0 + mesh.Uv0[i1].X * w1 + mesh.Uv0[i2].X * w2;
                            float v = 1f - (mesh.Uv0[i0].Y * w0 + mesh.Uv0[i1].Y * w1 + mesh.Uv0[i2].Y * w2);
                            int tx = Math.Clamp((int)(Fract(u) * tex.Width), 0, tex.Width - 1);
                            int ty = Math.Clamp((int)(Fract(v) * tex.Height), 0, tex.Height - 1);
                            int to = (ty * tex.Width + tx) * 4;
                            ar = tex.BaseColorRgba[to + 0] / 255f;
                            ag = tex.BaseColorRgba[to + 1] / 255f;
                            ab = tex.BaseColorRgba[to + 2] / 255f;
                            er = tex.EmissiveRgba[to + 0] / 255f;
                            eg = tex.EmissiveRgba[to + 1] / 255f;
                            eb = tex.EmissiveRgba[to + 2] / 255f;
                        }

                        float rimGlow = rim * (emissiveStyle ? 0.55f : 0.32f);
                        int co = pi * 4;
                        colorBuf[co + 0] = Math.Clamp(ar * diff + er * 1.1f + rimGlow * 0.15f, 0f, 1f);
                        colorBuf[co + 1] = Math.Clamp(ag * diff + eg * 1.2f + rimGlow * 0.95f, 0f, 1f);
                        colorBuf[co + 2] = Math.Clamp(ab * diff + eb * 1.1f + rimGlow * 0.48f, 0f, 1f);
                        colorBuf[co + 3] = 1f;
                    }
                }
            }
        }

        // Add subtle emerald silhouette glow halo behind weapon for clear inventory/rune readability
        var halo = new float[ssSize * ssSize];
        for (int y = 0; y < ssSize; y++)
            for (int x = 0; x < ssSize; x++)
                if (colorBuf[(y * ssSize + x) * 4 + 3] > 0.5f) halo[y * ssSize + x] = 1f;

        float[] glow = BoxBlur(BoxBlur(halo, ssSize, 10), ssSize, 10);
        float glowStrength = emissiveStyle ? 0.85f : 0.55f;
        var ssRgba = new byte[ssSize * ssSize * 4];
        for (int i = 0; i < ssSize * ssSize; i++)
        {
            int o = i * 4;
            float a = colorBuf[o + 3];
            float g = glow[i] * glowStrength;
            if (a > 0.5f)
            {
                ssRgba[o + 0] = (byte)Math.Clamp((int)(colorBuf[o + 0] * 255f), 0, 255);
                ssRgba[o + 1] = (byte)Math.Clamp((int)(colorBuf[o + 1] * 255f), 0, 255);
                ssRgba[o + 2] = (byte)Math.Clamp((int)(colorBuf[o + 2] * 255f), 0, 255);
                ssRgba[o + 3] = 255;
            }
            else if (g > 0.01f)
            {
                ssRgba[o + 0] = (byte)Math.Clamp((int)(0.14f * 255f), 0, 255);
                ssRgba[o + 1] = (byte)Math.Clamp((int)(0.92f * 255f), 0, 255);
                ssRgba[o + 2] = (byte)Math.Clamp((int)(0.46f * 255f), 0, 255);
                ssRgba[o + 3] = (byte)Math.Clamp((int)(g * 210f), 0, 255);
            }
        }

        var (out256, _, _) = Mk11DdsDecoder.DownsampleBox2x(ssRgba, ssSize, ssSize, false);
        return out256;
    }

    /// <summary>
    /// Renders a 256x256 emerald rune icon for Rune 2 ("Spinning Bo" / 翡翠棍花):
    /// spinning Bo Staff silhouettes overlaid with a luminous emerald windmill vortex ring.
    /// </summary>
    internal static byte[] RenderSpinningBoIcon(
        JadeMeshData staffMesh,
        Dictionary<string, BakedSurfaceTextures> texturesBySlot)
    {
        const int sz = 256;
        byte[] staffBase = RenderIcon(staffMesh, texturesBySlot, isStaff: true, emissiveStyle: true);
        var dst = new byte[sz * sz * 4];
        float half = sz * 0.5f;

        // Draw luminous emerald concentric vortex arcs + 3 rotated Bo Staff windmill spokes
        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float dx = (x + 0.5f - half) / half;
                float dy = (y + 0.5f - half) / half;
                float r = MathF.Sqrt(dx * dx + dy * dy);
                float ang = MathF.Atan2(dy, dx);

                // Soft circular emerald vortex glow & spiral energy streaks
                float ringOuter = MathF.Exp(-MathF.Pow((r - 0.72f) / 0.13f, 2f));
                float ringInner = MathF.Exp(-MathF.Pow((r - 0.42f) / 0.14f, 2f));
                float swirl = 0.55f + 0.45f * MathF.Sin(ang * 3f + r * 6.5f);
                float glow = (ringOuter * 0.92f + ringInner * 0.55f) * swirl * (r < 0.96f ? 1f : 0f);
                float core = MathF.Exp(-r * r * 14f) * 0.85f;

                float ar = 0.10f * glow + 0.65f * core;
                float ag = 0.95f * glow + 1.00f * core;
                float ab = 0.48f * glow + 0.82f * core;
                float aa = Math.Clamp(glow * 0.88f + core, 0f, 1f);

                // Composite 3 rotated samples of the real Bo Staff icon (0°, +60°, -60°), scaled slightly inward so all tips fit cleanly
                float[] angles = { 0f, MathF.PI / 3f, -MathF.PI / 3f };
                float[] weights = { 1.0f, 0.72f, 0.72f };
                for (int k = 0; k < 3; k++)
                {
                    float ca = MathF.Cos(angles[k]), sa = MathF.Sin(angles[k]);
                    float sx = (dx * ca - dy * sa) * 1.15f * half + half;
                    float sy = (dx * sa + dy * ca) * 1.15f * half + half;
                    int ix = (int)MathF.Round(sx), iy = (int)MathF.Round(sy);
                    if ((uint)ix >= sz || (uint)iy >= sz) continue;
                    int so = (iy * sz + ix) * 4;
                    float saVal = (staffBase[so + 3] / 255f) * weights[k];
                    if (saVal <= 0.01f) continue;
                    float sr = staffBase[so + 0] / 255f;
                    float sg = staffBase[so + 1] / 255f;
                    float sb = staffBase[so + 2] / 255f;
                    // Blend staff over background glow
                    ar = sr * saVal + ar * (1f - saVal * 0.65f);
                    ag = sg * saVal + ag * (1f - saVal * 0.65f);
                    ab = sb * saVal + ab * (1f - saVal * 0.65f);
                    aa = MathF.Max(aa, saVal);
                }

                int o = (y * sz + x) * 4;
                dst[o + 0] = (byte)Math.Clamp((int)(ar * 255f), 0, 255);
                dst[o + 1] = (byte)Math.Clamp((int)(ag * 255f), 0, 255);
                dst[o + 2] = (byte)Math.Clamp((int)(ab * 255f), 0, 255);
                dst[o + 3] = (byte)Math.Clamp((int)(aa * 255f), 0, 255);
            }
        }
        return dst;
    }

    /// <summary>
    /// Renders a 256x256 emerald rune icon for Rune 3 ("Staff Slam" / 伊甸震地):
    /// real Bo Staff plunging vertically into an exploding emerald concentric shockwave ring.
    /// </summary>
    internal static byte[] RenderStaffSlamIcon(
        JadeMeshData staffMesh,
        Dictionary<string, BakedSurfaceTextures> texturesBySlot)
    {
        const int sz = 256;
        byte[] staffBase = RenderIcon(staffMesh, texturesBySlot, isStaff: true, emissiveStyle: true);
        var dst = new byte[sz * sz * 4];
        float half = sz * 0.5f;
        // Rotate diagonal staff by -45° so it stands vertical plunging straight down into the shockwave crater
        float rot = -MathF.PI * 0.25f;
        float ca = MathF.Cos(rot), sa = MathF.Sin(rot);

        for (int y = 0; y < sz; y++)
        {
            for (int x = 0; x < sz; x++)
            {
                float nx = (x + 0.5f - half) / half;
                float ny = (y + 0.5f - half) / half;

                // Elliptical ground shockwave rings centered at (0, +0.52)
                float ex = nx;
                float ey = (ny - 0.50f) * 2.35f;
                float er = MathF.Sqrt(ex * ex + ey * ey);
                float wave1 = MathF.Exp(-MathF.Pow((er - 0.74f) / 0.11f, 2f));
                float wave2 = MathF.Exp(-MathF.Pow((er - 0.42f) / 0.12f, 2f));
                float impactCore = MathF.Exp(-(nx * nx * 16f + MathF.Pow(ny - 0.50f, 2f) * 24f));

                // Upward shockwave energy rays from impact point
                float rayAng = MathF.Atan2(ny - 0.50f, nx);
                float rays = ny < 0.55f
                    ? MathF.Pow(MathF.Max(0f, MathF.Cos((rayAng + MathF.PI * 0.5f) * 5f)), 4f)
                      * MathF.Exp(-MathF.Sqrt(nx * nx + MathF.Pow(ny - 0.50f, 2f)) * 2.1f) * 0.65f
                    : 0f;

                float gGlow = Math.Clamp(wave1 * 0.90f + wave2 * 0.75f + rays, 0f, 1.15f);
                float ar = 0.12f * gGlow + 0.80f * impactCore;
                float ag = 0.96f * gGlow + 1.00f * impactCore;
                float ab = 0.52f * gGlow + 0.88f * impactCore;
                float aa = Math.Clamp(gGlow * 0.92f + impactCore, 0f, 1f);

                // Vertical plunging staff shifted slightly up so bottom tip hits the crater center (0, +0.50)
                float px = nx;
                float py = (ny + 0.14f) * 1.12f;
                float sx = (px * ca - py * sa) * half + half;
                float sy = (px * sa + py * ca) * half + half;
                int ix = (int)MathF.Round(sx), iy = (int)MathF.Round(sy);
                if ((uint)ix < sz && (uint)iy < sz)
                {
                    int so = (iy * sz + ix) * 4;
                    float saVal = staffBase[so + 3] / 255f;
                    if (saVal > 0.02f)
                    {
                        float sr = staffBase[so + 0] / 255f;
                        float sg = staffBase[so + 1] / 255f;
                        float sb = staffBase[so + 2] / 255f;
                        ar = sr * saVal + ar * (1f - saVal * 0.55f);
                        ag = sg * saVal + ag * (1f - saVal * 0.55f);
                        ab = sb * saVal + ab * (1f - saVal * 0.55f);
                        aa = MathF.Max(aa, saVal);
                    }
                }

                int o = (y * sz + x) * 4;
                dst[o + 0] = (byte)Math.Clamp((int)(ar * 255f), 0, 255);
                dst[o + 1] = (byte)Math.Clamp((int)(ag * 255f), 0, 255);
                dst[o + 2] = (byte)Math.Clamp((int)(ab * 255f), 0, 255);
                dst[o + 3] = (byte)Math.Clamp((int)(aa * 255f), 0, 255);
            }
        }
        return dst;
    }

    private static Vector3 Project(Vector3 p, float cx, float cy, float scale, int size, bool isStaff, float thicken)
    {
        float dx = p.X - cx;
        float dy = p.Y - cy;
        if (isStaff)
        {
            // Expand perpendicular to the -45° diagonal (axis u = (1,-1)/sqrt2, perp v = (1,1)/sqrt2)
            float u = (dx - dy) * 0.70710678f;
            float v = (dx + dy) * 0.70710678f * thicken;
            dx = (u + v) * 0.70710678f;
            dy = (-u + v) * 0.70710678f;
        }
        return new Vector3(size * 0.5f + dx * scale, size * 0.5f - dy * scale, p.Z);
    }

    private static float Edge(Vector3 a, Vector3 b, Vector3 c) => (c.X - a.X) * (b.Y - a.Y) - (c.Y - a.Y) * (b.X - a.X);
    private static float Fract(float x) => x - MathF.Floor(x);

    private static float[] BoxBlur(float[] src, int size, int r)
    {
        var tmp = new float[size * size];
        var dst = new float[size * size];
        float inv = 1f / (2 * r + 1);
        for (int y = 0; y < size; y++)
        {
            float sum = 0f;
            for (int x = -r; x <= r; x++) sum += src[y * size + Math.Clamp(x, 0, size - 1)];
            for (int x = 0; x < size; x++)
            {
                tmp[y * size + x] = sum * inv;
                sum += src[y * size + Math.Clamp(x + r + 1, 0, size - 1)] - src[y * size + Math.Clamp(x - r, 0, size - 1)];
            }
        }
        for (int x = 0; x < size; x++)
        {
            float sum = 0f;
            for (int y = -r; y <= r; y++) sum += tmp[Math.Clamp(y, 0, size - 1) * size + x];
            for (int y = 0; y < size; y++)
            {
                dst[y * size + x] = sum * inv;
                sum += tmp[Math.Clamp(y + r + 1, 0, size - 1) * size + x] - tmp[Math.Clamp(y - r, 0, size - 1) * size + x];
            }
        }
        return dst;
    }
}
