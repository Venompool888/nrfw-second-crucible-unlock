using System.Numerics;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace CerimStudio;

internal static partial class StudioRig
{
    private sealed record Mask(Vector3[] Vertices, int[] VertexArmorBits);

    private static Mask ReadMask(AssetsFileInstance af, AssetTypeValueField meshBf)
    {
        var vd = meshBf["m_VertexData"];
        int vertexCount = vd["m_VertexCount"].AsInt;
        if (vertexCount <= 0) throw new InvalidDataException("Missing vertex data");

        byte[] vBytes = vd["m_DataSize"].AsByteArray;
        if (vBytes == null || vBytes.Length == 0)
        {
            var sd = meshBf["m_StreamData"];
            var path = sd["path"].AsString;
            var offset = sd["offset"].AsLong;
            var size = sd["size"].AsUInt;
            if (!string.IsNullOrEmpty(path) && size > 0)
                vBytes = ReadResS(af, path, offset, (int)size);
        }
        if (vBytes == null || vBytes.Length == 0) throw new InvalidDataException("Missing vertex data");

        var channels = vd["m_Channels"]["Array"].Children;
        var streamStrides = new int[4];
        foreach (var ch in channels)
        {
            byte s = ch["stream"].AsByte;
            byte dim = (byte)(ch["dimension"].AsByte & 0x0F);
            byte fmt = ch["format"].AsByte;
            byte off = ch["offset"].AsByte;
            if (dim == 0) continue;
            int end = off + dim * FormatSize(fmt);
            if (s >= streamStrides.Length) throw new InvalidDataException("Unsupported vertex stream");
            if (end > streamStrides[s]) streamStrides[s] = end;
        }
        var streamOffsets = new int[4];
        int acc = 0;
        for (int s = 0; s < 4; s++)
        {
            if (streamStrides[s] == 0) continue;
            streamOffsets[s] = acc;
            acc += Align16(streamStrides[s] * vertexCount);
        }

        var res = new Mask(new Vector3[vertexCount], new int[vertexCount]);

        void ReadChannel(int chIdx, Action<int, BinaryReader, byte, byte> reader)
        {
            if (chIdx >= channels.Count) throw new InvalidDataException("Missing position channel");
            var ch = channels[chIdx];
            byte dim = (byte)(ch["dimension"].AsByte & 0x0F);
            if (dim == 0) throw new InvalidDataException("Empty vertex channel");
            byte s = ch["stream"].AsByte;
            byte off = ch["offset"].AsByte;
            byte fmt = ch["format"].AsByte;
            int stride = streamStrides[s];
            int baseOff = streamOffsets[s];
            if (stride <= 0 || baseOff + (vertexCount - 1) * stride + off >= vBytes.Length)
                throw new InvalidDataException("Vertex data too short");
            using var ms = new MemoryStream(vBytes);
            using var br = new BinaryReader(ms);
            for (int v = 0; v < vertexCount; v++)
            {
                ms.Position = baseOff + v * stride + off;
                reader(v, br, fmt, dim);
            }
        }

        ReadChannel(0, (v, br, fmt, dim) =>
        {
            float x = ReadVal(br, fmt), y = ReadVal(br, fmt), z = ReadVal(br, fmt);
            res.Vertices[v] = new Vector3(-x, y, z);
        });

        if (channels.Count > 3 && (channels[3]["dimension"].AsByte & 15) != 0)
        {
            ReadChannel(3, (v, br, fmt, dim) =>
            {
                var red = fmt == 2 ? br.ReadByte() : (byte)Math.Clamp(MathF.Round(ReadVal(br, fmt) * 255f), 0, 255);
                if (red > 0 && red / 8 <= 25) res.VertexArmorBits[v] = 1 << (red / 8);
            });
        }
        return res;
    }

    private static byte[] ReadResS(AssetsFileInstance af, string streamPath, long offset, int size)
    {
        var fileName = Path.GetFileName(streamPath);
        if (af.parentBundle != null)
        {
            var dirInfos = af.parentBundle.file.BlockAndDirInfo.DirectoryInfos;
            for (int i = 0; i < dirInfos.Count; i++)
            {
                if (dirInfos[i].Name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                {
                    var reader = af.parentBundle.file.DataReader;
                    lock (reader)
                    {
                        reader.Position = dirInfos[i].Offset + offset;
                        return reader.ReadBytes(size);
                    }
                }
            }
        }
        return Array.Empty<byte>();
    }

    private static int FormatSize(byte fmt) => fmt switch
    {
        0 => 4, // Float32
        1 => 2, // Float16
        2 => 1, // UNorm8
        3 => 1, // SNorm8
        4 => 2, // UNorm16
        5 => 2, // SNorm16
        6 => 1, // UInt8
        7 => 1, // SInt8
        8 => 2, // UInt16
        9 => 2, // SInt16
        10 => 4, // UInt32
        11 => 4, // SInt32
        _ => 4
    };

    private static float ReadVal(BinaryReader br, byte fmt) => fmt switch
    {
        0 => br.ReadSingle(),
        1 => (float)BitConverter.UInt16BitsToHalf(br.ReadUInt16()),
        2 => br.ReadByte() / 255f,
        3 => Math.Max(-1f, br.ReadSByte() / 127f),
        4 => br.ReadUInt16() / 65535f,
        5 => Math.Max(-1f, br.ReadInt16() / 32767f),
        6 => br.ReadByte(),
        7 => br.ReadSByte(),
        8 => br.ReadUInt16(),
        9 => br.ReadInt16(),
        10 => br.ReadUInt32(),
        11 => br.ReadInt32(),
        _ => br.ReadSingle()
    };

    private static int Align16(int v) => (v + 15) & ~15;
}
