#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace CerimStudio.Mk11;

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
            dst[o + 0] = rawNormalRgba[o + 0];
            dst[o + 1] = rawNormalRgba[o + 1];
            if (rebuildZ)
            {
                float nx = rawNormalRgba[o + 0] / 127.5f - 1.0f;
                float ny = rawNormalRgba[o + 1] / 127.5f - 1.0f;
                float zSq = Math.Max(0f, 1f - nx * nx - ny * ny);
                dst[o + 2] = (byte)Math.Clamp((int)Math.Round((MathF.Sqrt(zSq) * 0.5f + 0.5f) * 255f), 0, 255);
            }
            else
            {
                dst[o + 2] = rawNormalRgba[o + 2];
            }
            dst[o + 3] = 255;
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

internal sealed record BakedGltfTextures(
    byte[]? BaseColorPng,
    byte[]? NormalPng,
    byte[]? MetallicRoughnessPng,
    byte[]? EmissivePng,
    float EmissiveFactor);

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
    public byte[] PaletteBytes { get; }
    public Dictionary<string, List<SurfaceMaterialEntry>> Meshes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Mk11SurfaceIndex(string indexJsonPath, string charCode)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(indexJsonPath));
        var root = doc.RootElement;

        byte[] pal = Array.Empty<byte>();
        if (root.TryGetProperty("palettes", out var palettes) && palettes.ValueKind == JsonValueKind.Object)
        {
            string preferred = $"{charCode.ToUpperInvariant()}_SKIN_A";
            JsonElement chosen = default;
            if (!palettes.TryGetProperty(preferred, out chosen))
                chosen = palettes.EnumerateObject().FirstOrDefault().Value;
            if (chosen.ValueKind == JsonValueKind.Array && chosen.GetArrayLength() > 0)
            {
                string? b64 = chosen[0].TryGetProperty("data", out var dEl) ? dEl.GetString() : null;
                if (!string.IsNullOrEmpty(b64))
                    pal = Convert.FromBase64String(b64);
            }
        }
        PaletteBytes = pal;

        if (root.TryGetProperty("meshes", out var meshes))
        {
            foreach (var meshProp in meshes.EnumerateObject())
            {
                var list = new List<SurfaceMaterialEntry>();
                foreach (var matEl in meshProp.Value.EnumerateArray())
                {
                    string name = matEl.TryGetProperty("name", out var ne) ? (ne.GetString() ?? "") : "";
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
    }

    private ReadOnlySpan<byte> GetPaletteRow(int row)
    {
        const int rowBytes = 256 * 4;
        if (PaletteBytes.Length < rowBytes) return ReadOnlySpan<byte>.Empty;
        int maxRows = PaletteBytes.Length / rowBytes;
        int clamped = Math.Clamp(row, 0, maxRows - 1);
        return PaletteBytes.AsSpan(clamped * rowBytes, rowBytes);
    }

    internal BakedGltfTextures BakeGltfMaterial(string surfacesRoot, SurfaceMaterialEntry entry, int maxResolution)
    {
        if (string.IsNullOrEmpty(entry.ColorDds))
            return new BakedGltfTextures(null, null, null, null, 0f);

        string colorPath = Path.Combine(surfacesRoot, entry.ColorDds);
        if (!File.Exists(colorPath))
            return new BakedGltfTextures(null, null, null, null, 0f);

        var (colRgba, w, h) = Mk11DdsDecoder.LoadDds(colorPath);

        byte[]? rawNorm = null; int nw = w, nh = h;
        if (!string.IsNullOrEmpty(entry.NormalDds) && File.Exists(Path.Combine(surfacesRoot, entry.NormalDds)))
            (rawNorm, nw, nh) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.NormalDds));

        byte[]? idRgba = null; int iw = w, ih = h;
        if (!string.IsNullOrEmpty(entry.IdDds) && File.Exists(Path.Combine(surfacesRoot, entry.IdDds)))
            (idRgba, iw, ih) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.IdDds));

        byte[]? toneRgba = null; int tw = w, th = h;
        if (!string.IsNullOrEmpty(entry.ToneDds) && File.Exists(Path.Combine(surfacesRoot, entry.ToneDds)))
            (toneRgba, tw, th) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.ToneDds));

        byte[]? rmaRgba = null; int rw = w, rh = h;
        if (!string.IsNullOrEmpty(entry.RmaDds) && File.Exists(Path.Combine(surfacesRoot, entry.RmaDds)))
            (rmaRgba, rw, rh) = Mk11DdsDecoder.LoadDds(Path.Combine(surfacesRoot, entry.RmaDds));

        int pxCount = w * h;
        var baseOut = new byte[pxCount * 4];
        var mrOut = new byte[pxCount * 4]; // glTF 2.0: R=AO, G=Roughness, B=Metallic
        var emisOut = new byte[pxCount * 4];
        byte[]? normOut = rawNorm != null ? Mk11DdsDecoder.ReconstructNormalRgb(rawNorm, nw, nh) : null;

        var palRow = GetPaletteRow(entry.Row);
        bool hasPal = palRow.Length >= 256 * 4;
        float lightLinR = hasPal ? SrgbToLinear(palRow[8 * 4 + 0] / 255f) : 0.8f;
        float lightLinG = hasPal ? SrgbToLinear(palRow[8 * 4 + 1] / 255f) : 0.35f;
        float lightLinB = hasPal ? SrgbToLinear(palRow[8 * 4 + 2] / 255f) : 0.05f;
        bool hasEmissive = entry.Parent.Contains("Emissive", StringComparison.OrdinalIgnoreCase) ||
                           entry.Name.Contains("Emissive", StringComparison.OrdinalIgnoreCase);
        bool anyEmissivePixel = false;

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

            float outLinR, outLinG, outLinB;
            if (!hasPal || idRgba == null || toneRgba == null)
            {
                outLinR = colR; outLinG = colG; outLinB = colB;
            }
            else
            {
                int band = Math.Min((int)MathF.Floor((idRgba[idO + 2] / 255f) * 16f), 15);
                float toneG = toneRgba[tnO + 1] / 255f;
                if (band == 0)
                {
                    outLinR = colR; outLinG = colG; outLinB = colB;
                }
                else
                {
                    int px = Math.Clamp((int)MathF.Floor(band * 16f + 0.5f + 15f * toneG), 0, 255);
                    float dyeR = SrgbToLinear(palRow[px * 4 + 0] / 255f);
                    float dyeG = SrgbToLinear(palRow[px * 4 + 1] / 255f);
                    float dyeB = SrgbToLinear(palRow[px * 4 + 2] / 255f);
                    outLinR = dyeR * Math.Clamp(colR / 0.21404f, 0.08f, 4.0f);
                    outLinG = dyeG * Math.Clamp(colG / 0.21404f, 0.08f, 4.0f);
                    outLinB = dyeB * Math.Clamp(colB / 0.21404f, 0.08f, 4.0f);
                }
            }

            baseOut[o + 0] = ToByteSrgb(outLinR);
            baseOut[o + 1] = ToByteSrgb(outLinG);
            baseOut[o + 2] = ToByteSrgb(outLinB);
            baseOut[o + 3] = colRgba[o + 3];

            float ao = toneRgba != null ? toneRgba[tnO + 2] / 255f : 1f;
            float metallic = rmaRgba != null
                ? Math.Clamp((rmaRgba[rmO + 1] / 255f) * 0.93f, 0f, 1f)
                : (IsMetalMaterial(entry) ? 0.85f : 0.1f);
            float roughness = rawNorm != null
                ? Math.Clamp(rawNorm[nmO + 3] / 255f, 0.22f, 0.94f)
                : 0.45f;

            // glTF 2.0 metallicRoughnessTexture: G = Roughness, B = Metallic; occlusionTexture: R = AO
            mrOut[o + 0] = (byte)Math.Clamp((int)Math.Round(ao * 255f), 0, 255);
            mrOut[o + 1] = (byte)Math.Clamp((int)Math.Round(roughness * 255f), 0, 255);
            mrOut[o + 2] = (byte)Math.Clamp((int)Math.Round(metallic * 255f), 0, 255);
            mrOut[o + 3] = 255;

            if (hasEmissive && rmaRgba != null)
            {
                float emisMask = rmaRgba[rmO + 0] / 255f;
                if (emisMask > 0.02f)
                {
                    anyEmissivePixel = true;
                    float e = emisMask * 1.6f;
                    emisOut[o + 0] = ToByteSrgb(Math.Clamp(lightLinR * e, 0f, 1f));
                    emisOut[o + 1] = ToByteSrgb(Math.Clamp(lightLinG * e, 0f, 1f));
                    emisOut[o + 2] = ToByteSrgb(Math.Clamp(lightLinB * e, 0f, 1f));
                }
            }
            emisOut[o + 3] = 255;
        }

        int curW = w, curH = h;
        while (curW > maxResolution || curH > maxResolution)
        {
            (baseOut, _, _) = Mk11DdsDecoder.DownsampleBox2x(baseOut, curW, curH, false);
            if (anyEmissivePixel)
                (emisOut, _, _) = Mk11DdsDecoder.DownsampleBox2x(emisOut, curW, curH, false);
            (mrOut, curW, curH) = Mk11DdsDecoder.DownsampleBox2x(mrOut, curW, curH, false);
        }
        if (normOut != null)
        {
            int nCurW = nw, nCurH = nh;
            while (nCurW > maxResolution || nCurH > maxResolution)
                (normOut, nCurW, nCurH) = Mk11DdsDecoder.DownsampleBox2x(normOut, nCurW, nCurH, true);
            nw = nCurW; nh = nCurH;
        }

        return new BakedGltfTextures(
            Mk11PngWriter.EncodeRgba(baseOut, curW, curH),
            normOut != null ? Mk11PngWriter.EncodeRgba(normOut, nw, nh) : null,
            Mk11PngWriter.EncodeRgba(mrOut, curW, curH),
            anyEmissivePixel ? Mk11PngWriter.EncodeRgba(emisOut, curW, curH) : null,
            anyEmissivePixel ? 1.5f : 0f);
    }

    private static bool IsMetalMaterial(SurfaceMaterialEntry e) =>
        e.Parent.Contains("Metal", StringComparison.OrdinalIgnoreCase);

    private static float SrgbToLinear(float c) =>
        c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static byte ToByteSrgb(float lin)
    {
        float c = Math.Clamp(lin, 0f, 1f);
        float srgb = c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
        return (byte)Math.Clamp((int)Math.Round(srgb * 255f), 0, 255);
    }
}
