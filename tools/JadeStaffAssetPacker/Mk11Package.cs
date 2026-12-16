#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace JadeStaffAssetPacker;

internal static class Mk11Oodle
{
    private static IntPtr _libHandle;

    internal static void Init(string dllPath)
    {
        if (_libHandle != IntPtr.Zero) return;
        if (!File.Exists(dllPath))
            throw new FileNotFoundException("Missing Oodle library required to decompress MK11 packages.", dllPath);

        _libHandle = NativeLibrary.Load(dllPath);
        NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(), (name, _, _) =>
        {
            if (string.Equals(name, "oo2core_5_win64.dll", StringComparison.OrdinalIgnoreCase))
                return _libHandle;
            return IntPtr.Zero;
        });
    }

    [DllImport("oo2core_5_win64.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern long OodleLZ_Decompress(
        byte[] srcBuf, long srcLen,
        byte[] dstBuf, long dstLen,
        int fuzzSafe, int checkCRC, int verbosity,
        IntPtr decBufBase, long decBufSize,
        IntPtr fpCallback, IntPtr callbackUserData,
        IntPtr decoderMemory, long decoderMemorySize,
        int threadPhase);

    internal static byte[] DecompressOodle(byte[] src, int srcOffset, int srcLen, int dstLen)
    {
        byte[] slice = srcOffset == 0 && srcLen == src.Length ? src : src.AsSpan(srcOffset, srcLen).ToArray();
        var dst = new byte[dstLen];
        long res = OodleLZ_Decompress(slice, srcLen, dst, dstLen, 1, 0, 0, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, 3);
        if (res != dstLen)
            throw new InvalidDataException($"OodleLZ_Decompress returned {res}, expected {dstLen}.");
        return dst;
    }

    internal static byte[] DecompressZlib(byte[] src, int srcOffset, int srcLen, int dstLen)
    {
        using var ms = new MemoryStream(src, srcOffset, srcLen, writable: false);
        using var z = new ZLibStream(ms, CompressionMode.Decompress);
        var dst = new byte[dstLen];
        int read = 0;
        while (read < dstLen)
        {
            int n = z.Read(dst, read, dstLen - read);
            if (n == 0) break;
            read += n;
        }
        if (read != dstLen)
            throw new InvalidDataException($"Zlib decompressed {read}, expected {dstLen}.");
        return dst;
    }

    internal static byte[] DecompressUe3Chunk(byte[] fileBytes, long fileOffset)
    {
        using var ms = new MemoryStream(fileBytes, (int)fileOffset, fileBytes.Length - (int)fileOffset, writable: false);
        using var br = new BinaryReader(ms);
        ulong tag = br.ReadUInt64();
        if ((uint)tag != 0x9E2A83C1u)
            throw new InvalidDataException($"Bad UE3 chunk tag 0x{tag:X16} at offset 0x{fileOffset:X}.");

        long blockSize = br.ReadInt64();
        _ = br.ReadInt64(); // totalComp
        long totalUncomp = br.ReadInt64();
        if (blockSize <= 0) blockSize = 0x20000;

        int numBlocks = (int)((totalUncomp + blockSize - 1) / blockSize);
        var blocks = new (long comp, long uncomp)[numBlocks];
        for (int i = 0; i < numBlocks; i++)
            blocks[i] = (br.ReadInt64(), br.ReadInt64());

        var output = new byte[totalUncomp];
        int outPos = 0;
        for (int i = 0; i < numBlocks; i++)
        {
            var (comp, uncomp) = blocks[i];
            int dataOffset = (int)(fileOffset + ms.Position);
            byte first = fileBytes[dataOffset];
            byte[] decoded;
            if (comp == uncomp)
                decoded = fileBytes.AsSpan(dataOffset, (int)comp).ToArray();
            else if (first == 0x78)
                decoded = DecompressZlib(fileBytes, dataOffset, (int)comp, (int)uncomp);
            else
                decoded = DecompressOodle(fileBytes, dataOffset, (int)comp, (int)uncomp);

            Buffer.BlockCopy(decoded, 0, output, outPos, (int)uncomp);
            outPos += (int)uncomp;
            ms.Position += comp;
        }
        return output;
    }
}

internal sealed class Mk11Section
{
    public string Name { get; init; } = "";
    public long UncompressedOffset { get; init; }
    public long UncompressedSize { get; init; }
    public List<(long uncompOff, long uncompSize, long compOff, long compSize)> SubChunks { get; } = new();
}

internal sealed record Mk11Import(int Index, int OuterIndex, string ObjectName, int ObjectNumber);

internal sealed record Mk11Export(
    int Index,
    int ClassIndex,
    int OuterIndex,
    string ObjectName,
    int ObjectNumber,
    long SerialSize,
    long SerialOffset);

internal sealed class Mk11Package
{
    public string FilePath { get; }
    public byte[] RawBytes { get; }
    public List<Mk11Section> Sections { get; } = new();
    public List<string> Names { get; } = new();
    public List<Mk11Import> Imports { get; } = new();
    public List<Mk11Export> Exports { get; } = new();

    private readonly Dictionary<int, byte[]> _sectionCache = new();
    private long _nameOffset;
    private int _nameCount;
    private long _exportOffset;
    private int _exportCount;
    private long _importOffset;
    private int _importCount;

    public Mk11Package(string filePath)
    {
        FilePath = filePath;
        RawBytes = File.ReadAllBytes(filePath);
        ParseHeader();
        ParseTables();
    }

    private void ParseHeader()
    {
        using var ms = new MemoryStream(RawBytes, writable: false);
        using var br = new BinaryReader(ms);

        uint tag = br.ReadUInt32();
        if (tag != 0x9E2A83C1u)
            throw new InvalidDataException($"Invalid .xxx tag 0x{tag:X8}.");

        ms.Position = 0x28;
        _nameCount = br.ReadInt32();
        _nameOffset = br.ReadInt64();
        _exportCount = br.ReadInt32();
        _exportOffset = br.ReadInt64();
        _importCount = br.ReadInt32();
        _importOffset = br.ReadInt64();

        ms.Position = 0x68;
        int sectionCount = br.ReadInt32();
        for (int i = 0; i < sectionCount; i++)
        {
            int strLen = br.ReadInt32();
            string name = strLen > 0
                ? Encoding.ASCII.GetString(br.ReadBytes(strLen)).TrimEnd('\0')
                : "";
            long uOff = br.ReadInt64();
            long uSize = br.ReadInt64();
            _ = br.ReadInt64(); // cOff
            _ = br.ReadInt64(); // cSize
            int subCount = br.ReadInt32();
            var sec = new Mk11Section
            {
                Name = name,
                UncompressedOffset = uOff,
                UncompressedSize = uSize,
            };
            for (int j = 0; j < subCount; j++)
                sec.SubChunks.Add((br.ReadInt64(), br.ReadInt64(), br.ReadInt64(), br.ReadInt64()));
            Sections.Add(sec);
        }
    }

    private byte[] GetSectionBytes(int idx)
    {
        if (_sectionCache.TryGetValue(idx, out var cached))
            return cached;

        var sec = Sections[idx];
        var result = new byte[sec.UncompressedSize];
        foreach (var (uOff, uSize, cOff, _) in sec.SubChunks)
        {
            byte[] part = Mk11Oodle.DecompressUe3Chunk(RawBytes, cOff);
            Buffer.BlockCopy(part, 0, result, (int)(uOff - sec.UncompressedOffset), (int)uSize);
        }
        _sectionCache[idx] = result;
        return result;
    }

    private (byte[] buffer, int relOffset) ResolveOffset(long uncompressedOffset)
    {
        for (int i = 0; i < Sections.Count; i++)
        {
            var sec = Sections[i];
            if (uncompressedOffset >= sec.UncompressedOffset &&
                uncompressedOffset < sec.UncompressedOffset + sec.UncompressedSize)
            {
                return (GetSectionBytes(i), (int)(uncompressedOffset - sec.UncompressedOffset));
            }
        }
        throw new ArgumentOutOfRangeException(nameof(uncompressedOffset), $"Offset 0x{uncompressedOffset:X} not in package sections.");
    }

    public byte[] ReadExportBytes(Mk11Export exp)
    {
        var (buf, rel) = ResolveOffset(exp.SerialOffset);
        int len = (int)Math.Min(exp.SerialSize, buf.Length - rel);
        var data = new byte[len];
        Buffer.BlockCopy(buf, rel, data, 0, len);
        return data;
    }

    public string GetName(int idx) => idx >= 0 && idx < Names.Count ? Names[idx] : $"<bad_name_{idx}>";

    public string GetName(long fname)
    {
        int idx = (int)(fname & 0xFFFFFFFFL);
        int num = (int)((fname >> 32) & 0xFFFFFFFFL);
        string baseName = GetName(idx);
        return num > 0 ? $"{baseName}_{num - 1}" : baseName;
    }

    public string GetObjectName(int objIndex)
    {
        if (objIndex == 0) return "None";
        if (objIndex < 0)
        {
            int idx = -objIndex - 1;
            return idx < Imports.Count ? Imports[idx].ObjectName : $"<imp_{objIndex}>";
        }
        int eIdx = objIndex - 1;
        return eIdx < Exports.Count ? Exports[eIdx].ObjectName : $"<exp_{objIndex}>";
    }

    public string GetClassName(Mk11Export exp) => exp.ClassIndex == 0 ? "Class" : GetObjectName(exp.ClassIndex);

    private void ParseTables()
    {
        var (hdr, nameRel) = ResolveOffset(_nameOffset);
        long baseOff = _nameOffset - nameRel;

        using var ms = new MemoryStream(hdr, writable: false);
        using var br = new BinaryReader(ms);

        ms.Position = _nameOffset - baseOff;
        for (int i = 0; i < _nameCount; i++)
        {
            int len = br.ReadInt32();
            if (len >= 0)
                Names.Add(Encoding.ASCII.GetString(br.ReadBytes(len)).TrimEnd('\0'));
            else
                Names.Add(Encoding.Unicode.GetString(br.ReadBytes(-len * 2)).TrimEnd('\0'));
        }

        ms.Position = _importOffset - baseOff;
        for (int i = 0; i < _importCount; i++)
        {
            int outerIdx = br.ReadInt32();
            int nameIdx = br.ReadInt32();
            int nameNum = br.ReadInt32();
            _ = br.ReadInt32();
            _ = br.ReadInt32();
            Imports.Add(new Mk11Import(-(i + 1), outerIdx, GetName(nameIdx), nameNum));
        }

        ms.Position = _exportOffset - baseOff;
        for (int i = 0; i < _exportCount; i++)
        {
            int classIdx = br.ReadInt32();
            int outerIdx = br.ReadInt32();
            int nameIdx = br.ReadInt32();
            int nameNum = br.ReadInt32();
            _ = br.ReadInt32(); // superIdx
            _ = br.ReadInt32(); // archIdx
            _ = br.ReadUInt32(); // objFlags
            _ = br.ReadBytes(16); // guid
            _ = br.ReadInt32(); // classHintIdx
            _ = br.ReadInt32(); // classHintNum
            long serialSize = br.ReadInt32();
            long serialOffset = br.ReadInt64();
            _ = br.ReadInt32(); // exportFlags
            _ = br.ReadInt32();
            _ = br.ReadInt32();
            string objName = nameNum > 0 ? $"{GetName(nameIdx)}_{nameNum - 1}" : GetName(nameIdx);
            Exports.Add(new Mk11Export(i + 1, classIdx, outerIdx, objName, nameNum, serialSize, serialOffset));
        }
    }
}

internal sealed record Mk11Property(string Name, string Type, int Size, int ArrayIndex, long EndOffset);

internal static class Mk11PropertyReader
{
    internal static (List<Mk11Property> props, long binaryStartOffset) ReadProperties(Mk11Package pkg, byte[] data, int startOffset = 0)
    {
        var props = new List<Mk11Property>();
        using var ms = new MemoryStream(data, writable: false);
        ms.Position = startOffset;
        using var br = new BinaryReader(ms);

        while (ms.Position + 8 <= data.Length)
        {
            long propStart = ms.Position;
            int nameIdx = br.ReadInt32();
            _ = br.ReadInt32();
            if (nameIdx < 0 || nameIdx >= pkg.Names.Count)
            {
                ms.Position = propStart;
                break;
            }
            string propName = pkg.Names[nameIdx];
            if (propName == "None")
                return (props, ms.Position);

            int typeIdx = br.ReadInt32();
            _ = br.ReadInt32();
            string propType = typeIdx >= 0 && typeIdx < pkg.Names.Count ? pkg.Names[typeIdx] : "";
            int size = br.ReadInt32();
            int arrayIdx = br.ReadInt32();

            switch (propType)
            {
                case "StructProperty":
                case "ByteProperty":
                    ms.Position += 8 + size;
                    break;
                case "BoolProperty":
                    ms.Position += size == 0 ? 4 : size;
                    break;
                case "EnumProperty":
                    ms.Position += Math.Max(1, size);
                    break;
                default:
                    ms.Position += size;
                    break;
            }
            if (ms.Position > data.Length) break;
            props.Add(new Mk11Property(propName, propType, size, arrayIdx, ms.Position));
        }
        return (props, ms.Position);
    }
}

internal sealed class Mk11PsfArchive : IDisposable
{
    private readonly FileStream? _fs;
    private readonly BinaryReader? _br;
    private readonly List<(long offset, long compSize, long uncompSize, int blockCount)> _chunks = new();
    private readonly Dictionary<(int exportIdx, int lodIdx), int> _meshChunks = new();

    public Mk11PsfArchive(Mk11Package pkg, string? psfPath)
    {
        if (!string.IsNullOrEmpty(psfPath) && File.Exists(psfPath))
        {
            _fs = File.OpenRead(psfPath);
            _br = new BinaryReader(_fs);
            while (_fs.Position + 32 <= _fs.Length)
            {
                long pos = _fs.Position;
                uint tag = (uint)_br.ReadUInt64();
                if (tag != 0x9E2A83C1u) break;
                long bs = _br.ReadInt64();
                long tc = _br.ReadInt64();
                long tu = _br.ReadInt64();
                if (bs <= 0) bs = 0x20000;
                int nb = (int)((tu + bs - 1) / bs);
                _chunks.Add((pos, tc, tu, nb));
                _fs.Position = pos + 32 + nb * 16 + tc;
            }
        }

        int cur = 0;
        foreach (var e in pkg.Exports.Where(x => pkg.GetClassName(x) == "SkeletalMesh"))
        {
            byte[] d = pkg.ReadExportBytes(e);
            var (_, bo) = Mk11PropertyReader.ReadProperties(pkg, d, 0);
            if (d.Length - (int)bo < 20) continue;
            int lodCount = BitConverter.ToInt32(d, (int)bo);
            int p = (int)bo + 8;
            for (int l = 0; l < lodCount; l++)
            {
                if (p + 25 > d.Length || d[p] != 1) break;
                uint sz = BitConverter.ToUInt32(d, p + 13);
                if (cur < _chunks.Count && _chunks[cur].uncompSize == sz)
                    _meshChunks[(e.Index, l)] = cur++;
                else
                    break;
                p += 25;
            }
        }
    }

    public byte[]? ReadMeshLod(int exportIdx, int lodIdx = 0)
    {
        if (!_meshChunks.TryGetValue((exportIdx, lodIdx), out int chunkIdx))
            return null;
        if (_fs == null || _br == null)
            throw new InvalidOperationException("PSF archive stream is not open.");
        var c = _chunks[chunkIdx];
        _fs.Position = c.offset;
        int totalLen = (int)(32 + c.blockCount * 16 + c.compSize);
        byte[] raw = _br.ReadBytes(totalLen);
        return Mk11Oodle.DecompressUe3Chunk(raw, 0);
    }

    public void Dispose()
    {
        _br?.Dispose();
        _fs?.Dispose();
    }
}
