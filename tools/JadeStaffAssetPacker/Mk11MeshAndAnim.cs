#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using NRFWJadeStaff;

namespace JadeStaffAssetPacker;

internal sealed record Mk11SkeletonData(
    string[] BoneNames,
    short[] ParentIndices,
    Vector3[] LocalPositions,
    Quaternion[] LocalRotations);

internal sealed record Mk11MeshSection(int MaterialIndex, int BaseIndex, int NumTriangles);

internal sealed class Mk11SkeletalMeshData
{
    public string Name { get; init; } = "";
    public Mk11SkeletonData Skeleton { get; init; } = null!;
    public List<Mk11MeshSection> Sections { get; } = new();
    public ushort[] Indices { get; init; } = Array.Empty<ushort>();
    public Vector3[] Positions { get; init; } = Array.Empty<Vector3>();
    public Vector3[] Normals { get; init; } = Array.Empty<Vector3>();
    public Vector2[] UVs { get; init; } = Array.Empty<Vector2>();
    public ushort[] Joints { get; init; } = Array.Empty<ushort>();  // 4 per vert
    public byte[] Weights { get; init; } = Array.Empty<byte>();     // 4 per vert
    public List<string> MaterialNames { get; } = new();
}

internal sealed record Mk11AnimTrack(
    string BoneName,
    float[]? RotTimes,
    float[]? RotValues,
    float[]? TransTimes,
    float[]? TransValues);

internal sealed record Mk11AnimClip(
    string Name,
    float Duration,
    int NumFrames,
    List<Mk11AnimTrack> Tracks)
{
    internal Mk11AnimTrack? FindTrack(string boneName) =>
        Tracks.FirstOrDefault(t => string.Equals(t.BoneName, boneName, StringComparison.Ordinal));
}

internal static class Mk11Coords
{
    // UE3 (+X fwd, +Y right, +Z up, cm, LH) -> glTF (+Z fwd, +X left, +Y up, m, RH)
    internal static Vector3 UePosToGltf(Vector3 p) => new(-p.Y * 0.01f, p.Z * 0.01f, p.X * 0.01f);

    internal static Vector3 UeDirToGltf(Vector3 d)
    {
        var v = new Vector3(-d.Y, d.Z, d.X);
        float len = v.Length();
        return len > 1e-6f ? v / len : Vector3.UnitY;
    }

    internal static Quaternion UeQuatToGltf(Quaternion q)
    {
        var g = new Quaternion(q.Y, -q.Z, -q.X, q.W);
        float lenSq = g.LengthSquared();
        return lenSq > 1e-12f ? Quaternion.Normalize(g) : Quaternion.Identity;
    }

    // glTF RH (+X left, +Y up, +Z fwd) -> Unity LH (+X right, +Y up, +Z fwd) via X-axis mirror.
    internal static Vec3 GltfToUnityPos(Vector3 p) => new(-p.X, p.Y, p.Z);

    internal static Vec3 GltfToUnityDir(Vector3 d)
    {
        var v = new Vector3(-d.X, d.Y, d.Z);
        float len = v.Length();
        if (len > 1e-6f) v /= len;
        return new Vec3(v.X, v.Y, v.Z);
    }

    internal static Quat GltfToUnityQuat(Quaternion q)
    {
        var u = new Quat(q.X, -q.Y, -q.Z, q.W);
        return u.Normalized();
    }
}

internal static class Mk11SkeletalMeshParser
{
    internal static Mk11SkeletalMeshData ParseMesh(Mk11Package pkg, Mk11PsfArchive psf, string objectName, int lodIndex = 0)
    {
        var meshExp = pkg.Exports.FirstOrDefault(e =>
            pkg.GetClassName(e) == "SkeletalMesh" &&
            string.Equals(e.ObjectName, objectName, StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"SkeletalMesh '{objectName}' not found in package.");

        byte[] md = pkg.ReadExportBytes(meshExp);
        var (props, _) = Mk11PropertyReader.ReadProperties(pkg, md, 0);

        Mk11Export? skelExp = null;
        var skelProp = props.FirstOrDefault(p => p.Name == "Skeleton");
        if (skelProp != null)
        {
            int idx = BitConverter.ToInt32(md, (int)(skelProp.EndOffset - 4));
            if (idx > 0 && idx <= pkg.Exports.Count) skelExp = pkg.Exports[idx - 1];
        }
        skelExp ??= pkg.Exports.FirstOrDefault(x => pkg.GetClassName(x) == "Skeleton" && x.OuterIndex == meshExp.Index)
            ?? throw new InvalidDataException($"Skeleton not found for '{objectName}'.");

        var skeleton = ParseSkeleton(pkg, skelExp);
        byte[] lod = psf.ReadMeshLod(meshExp.Index, lodIndex)
            ?? throw new InvalidDataException($"Missing PSF LOD {lodIndex} for '{objectName}'.");

        int pos = 0;
        int secCount = BitConverter.ToInt32(lod, pos); pos += 4;
        var sections = new List<Mk11MeshSection>(secCount);
        for (int i = 0; i < secCount; i++)
        {
            ushort matIdx = BitConverter.ToUInt16(lod, pos + 0);
            int baseIdx = BitConverter.ToInt32(lod, pos + 4);
            int numTris = BitConverter.ToInt32(lod, pos + 8);
            sections.Add(new Mk11MeshSection(matIdx, baseIdx, numTris));
            pos += 15;
        }

        pos += 4; // idxUnk
        int idxCount = BitConverter.ToInt32(lod, pos); pos += 4;
        var indices = new ushort[idxCount];
        Buffer.BlockCopy(lod, pos, indices, 0, idxCount * 2);
        pos += idxCount * 2;

        // Positions
        pos += 4;
        int posStride = BitConverter.ToInt32(lod, pos); pos += 4;
        int numVerts = BitConverter.ToInt32(lod, pos); pos += 4;
        pos += 4;
        var positions = new Vector3[numVerts];
        for (int i = 0; i < numVerts; i++)
        {
            positions[i] = new Vector3(
                BitConverter.ToSingle(lod, pos + i * posStride + 0),
                BitConverter.ToSingle(lod, pos + i * posStride + 4),
                BitConverter.ToSingle(lod, pos + i * posStride + 8));
        }
        pos += numVerts * posStride;

        // Tangents -> Normals
        int tanStride = BitConverter.ToInt32(lod, pos); pos += 4;
        int tanCount = BitConverter.ToInt32(lod, pos); pos += 4;
        pos += 4;
        var normals = new Vector3[numVerts];
        for (int i = 0; i < numVerts; i++)
        {
            uint tanZ = BitConverter.ToUInt32(lod, pos + i * tanStride + 4);
            var n = new Vector3(Sign10(tanZ), Sign10(tanZ >> 10), Sign10(tanZ >> 20));
            float len = n.Length();
            normals[i] = len > 1e-5f ? n / len : Vector3.UnitZ;
        }
        pos += tanCount * tanStride;

        // SkinWeights stream
        _ = lod[pos++]; // swFlag
        int swStride = BitConverter.ToInt32(lod, pos); pos += 4;
        int swCount = BitConverter.ToInt32(lod, pos); pos += 4;
        pos += 4;
        int swDataPos = pos;
        pos += swCount * swStride;

        // UVs
        _ = BitConverter.ToInt32(lod, pos); pos += 4; // numTexCoords
        int uvStride = BitConverter.ToInt32(lod, pos); pos += 4;
        int uvCount = BitConverter.ToInt32(lod, pos); pos += 4;
        pos += 4;
        var uvs = new Vector2[numVerts];
        for (int i = 0; i < numVerts; i++)
        {
            float u = (float)BitConverter.ToHalf(lod, pos + i * uvStride + 0);
            float v = (float)BitConverter.ToHalf(lod, pos + i * uvStride + 2);
            uvs[i] = new Vector2(u, v);
        }
        pos += uvCount * uvStride;

        // Optional color/extra streams
        int searchStart = pos;
        while (true)
        {
            bool consumed = false;
            for (int shift = 0; shift <= 12; shift += 4)
            {
                if (searchStart + shift + 12 > lod.Length) break;
                int st = BitConverter.ToInt32(lod, searchStart + shift);
                int c1 = BitConverter.ToInt32(lod, searchStart + shift + 4);
                int c2 = BitConverter.ToInt32(lod, searchStart + shift + 8);
                if ((st is 4 or 8 or 12 or 16) && c1 == numVerts && c2 == numVerts)
                {
                    searchStart = searchStart + shift + 12 + numVerts * st;
                    consumed = true;
                    break;
                }
            }
            if (!consumed) break;
        }

        int found = -1;
        for (int off = 0; off <= 64 && searchStart + off + 8 <= lod.Length; off += 4)
        {
            int v0 = BitConverter.ToInt32(lod, searchStart + off);
            int v1 = BitConverter.ToInt32(lod, searchStart + off + 4);
            if (v0 == numVerts && v1 >= 1 && v1 <= 64)
            {
                found = searchStart + off + 4;
                break;
            }
        }
        if (found < 0)
            throw new InvalidDataException($"Could not locate chunk bone maps in '{objectName}'.");
        pos = found;

        int chunkCount = BitConverter.ToInt32(lod, pos); pos += 4;
        var joints = new ushort[numVerts * 4];
        var weights = new byte[numVerts * 4];

        for (int c = 0; c < chunkCount; c++)
        {
            uint baseV = BitConverter.ToUInt32(lod, pos);
            pos += 20;
            int bmCnt = BitConverter.ToInt32(lod, pos); pos += 4;
            var bm = new ushort[bmCnt];
            for (int b = 0; b < bmCnt; b++)
            {
                bm[b] = BitConverter.ToUInt16(lod, pos);
                pos += 2;
            }
            int numRigid = BitConverter.ToInt32(lod, pos); pos += 4;
            int numSoft = BitConverter.ToInt32(lod, pos); pos += 4;
            _ = BitConverter.ToInt32(lod, pos); pos += 4; // maxInf

            int startV = (int)baseV;
            int endV = Math.Min(numVerts, startV + numRigid + numSoft);
            for (int v = startV; v < endV; v++)
            {
                if (swStride == 8)
                {
                    int o = swDataPos + v * 8;
                    ulong packed = 0;
                    for (int k = 0; k < 5; k++) packed |= (ulong)lod[o + k] << (k * 8);
                    int b0 = (int)(packed & 0x3FF);
                    int b1 = (int)((packed >> 10) & 0x3FF);
                    int b2 = (int)((packed >> 20) & 0x3FF);
                    int b3 = (int)((packed >> 30) & 0x3FF);
                    byte w0 = lod[o + 5], w1 = lod[o + 6], w2 = lod[o + 7];
                    byte w3 = (byte)Math.Max(0, 255 - (w0 + w1 + w2));
                    joints[v * 4 + 0] = MapBone(bm, b0, skeleton.BoneNames.Length);
                    joints[v * 4 + 1] = MapBone(bm, b1, skeleton.BoneNames.Length);
                    joints[v * 4 + 2] = MapBone(bm, b2, skeleton.BoneNames.Length);
                    joints[v * 4 + 3] = MapBone(bm, b3, skeleton.BoneNames.Length);
                    weights[v * 4 + 0] = w0;
                    weights[v * 4 + 1] = w1;
                    weights[v * 4 + 2] = w2;
                    weights[v * 4 + 3] = w3;
                    if (w0 + w1 + w2 + w3 == 0) weights[v * 4 + 0] = 255;
                }
                else if (swStride == 4)
                {
                    // Critical MK11 gear weapon format (swFlag=1, swStride=4, maxInf=1):
                    // 4-byte little-endian BoneMap index per vertex (enables 3-blade Razor-Rang unfolding & staff telescoping).
                    int bmIdx = BitConverter.ToInt32(lod, swDataPos + v * 4);
                    joints[v * 4 + 0] = MapBone(bm, bmIdx, skeleton.BoneNames.Length);
                    weights[v * 4 + 0] = 255;
                }
                else
                {
                    joints[v * 4 + 0] = bm.Length > 0 ? MapBone(bm, 0, skeleton.BoneNames.Length) : (ushort)0;
                    weights[v * 4 + 0] = 255;
                }
            }
        }

        var result = new Mk11SkeletalMeshData
        {
            Name = meshExp.ObjectName,
            Skeleton = skeleton,
            Indices = indices,
            Positions = positions,
            Normals = normals,
            UVs = uvs,
            Joints = joints,
            Weights = weights,
        };
        result.Sections.AddRange(sections);

        // Extract material names from LODProperties.Materials
        var matProp = props.FirstOrDefault(p => p.Name == "Materials");
        if (matProp != null)
        {
            int mp = (int)(matProp.EndOffset - matProp.Size);
            int cnt = BitConverter.ToInt32(md, mp);
            for (int i = 0; i < cnt && mp + 4 + i * 4 + 4 <= md.Length; i++)
            {
                int objIdx = BitConverter.ToInt32(md, mp + 4 + i * 4);
                result.MaterialNames.Add(pkg.GetObjectName(objIdx));
            }
        }
        return result;
    }

    private static Mk11SkeletonData ParseSkeleton(Mk11Package pkg, Mk11Export skelExp)
    {
        byte[] sb = pkg.ReadExportBytes(skelExp);
        var (props, skelBin) = Mk11PropertyReader.ReadProperties(pkg, sb, 0);
        int boneCount = BitConverter.ToInt32(sb, (int)skelBin);
        var boneNames = new string[boneCount];
        for (int i = 0; i < boneCount; i++) boneNames[i] = $"Bone_{i}";

        var mapProp = props.FirstOrDefault(p => p.Name == "NameIndexMap");
        if (mapProp != null)
        {
            long mapStart = mapProp.EndOffset - mapProp.Size;
            int mapCount = BitConverter.ToInt32(sb, (int)mapStart);
            for (int i = 0; i < mapCount; i++)
            {
                int nIdx = BitConverter.ToInt32(sb, (int)mapStart + 4 + i * 12);
                int nNum = BitConverter.ToInt32(sb, (int)mapStart + 4 + i * 12 + 4);
                int bIdx = BitConverter.ToInt32(sb, (int)mapStart + 4 + i * 12 + 8);
                string bn = nNum > 0 ? $"{pkg.GetName(nIdx)}_{nNum - 1}" : pkg.GetName(nIdx);
                if (bIdx >= 0 && bIdx < boneCount) boneNames[bIdx] = bn;
            }
        }

        var localPos = new Vector3[boneCount];
        var localRot = new Quaternion[boneCount];
        int tOff = (int)skelBin + 4;
        for (int i = 0; i < boneCount; i++)
        {
            float qx = BitConverter.ToSingle(sb, tOff + i * 28 + 0);
            float qy = BitConverter.ToSingle(sb, tOff + i * 28 + 4);
            float qz = BitConverter.ToSingle(sb, tOff + i * 28 + 8);
            float qw = BitConverter.ToSingle(sb, tOff + i * 28 + 12);
            float px = BitConverter.ToSingle(sb, tOff + i * 28 + 16);
            float py = BitConverter.ToSingle(sb, tOff + i * 28 + 20);
            float pz = BitConverter.ToSingle(sb, tOff + i * 28 + 24);
            localRot[i] = Quaternion.Normalize(new Quaternion(qx, qy, qz, qw));
            localPos[i] = new Vector3(px, py, pz);
        }

        int parentOff = (int)skelBin + 4 + boneCount * 28 + 4 + boneCount * 64 + 4 + boneCount * 16 + 4 + boneCount * 4 + 4;
        var parents = new short[boneCount];
        if (parentOff + boneCount * 2 <= sb.Length && BitConverter.ToInt32(sb, parentOff - 4) == boneCount)
        {
            for (int i = 0; i < boneCount; i++)
                parents[i] = BitConverter.ToInt16(sb, parentOff + i * 2);
        }
        return new Mk11SkeletonData(boneNames, parents, localPos, localRot);
    }

    private static ushort MapBone(ushort[] bm, int localIdx, int boneCount)
    {
        if (localIdx < 0 || localIdx >= bm.Length) return 0;
        ushort sk = bm[localIdx];
        return sk < boneCount ? sk : (ushort)0;
    }

    private static float Sign10(uint v)
    {
        int s = (int)(v & 0x3FFu);
        if ((s & 0x200) != 0) s -= 1024;
        return s / 511.0f;
    }
}

internal static class Mk11AnimDecoder
{
    internal static Mk11AnimClip Decode(Mk11Package pkg, string animName)
    {
        string? outerFilter = null;
        string targetName = animName;
        int dot = animName.IndexOf('.');
        if (dot > 0 && dot < animName.Length - 1)
        {
            outerFilter = animName[..dot];
            targetName = animName[(dot + 1)..];
        }

        var exp = pkg.Exports.FirstOrDefault(e =>
            pkg.GetClassName(e) == "AnimSequence" &&
            string.Equals(e.ObjectName, targetName, StringComparison.OrdinalIgnoreCase) &&
            (outerFilter == null || string.Equals(pkg.GetObjectName(e.OuterIndex), outerFilter, StringComparison.OrdinalIgnoreCase)))
            ?? throw new KeyNotFoundException($"AnimSequence '{animName}' not found in package.");

        byte[] raw = pkg.ReadExportBytes(exp);
        using var ms = new MemoryStream(raw, writable: false);
        using var br = new BinaryReader(ms);

        var trackBoneNames = new List<string>();
        while (ms.Position + 8 <= ms.Length)
        {
            string prop = pkg.GetName(br.ReadInt64());
            if (prop == "None") break;
            string type = pkg.GetName(br.ReadInt64());
            int sz = br.ReadInt32();
            _ = br.ReadInt32();

            if (type == "BoolProperty")
                ms.Position += sz == 0 ? 1 : sz;
            else if (type is "ByteProperty" or "StructProperty")
            {
                _ = br.ReadInt64();
                ms.Position += sz;
            }
            else if (prop == "TrackBoneNames" && type == "ArrayProperty")
            {
                long endPos = ms.Position + sz;
                int cnt = br.ReadInt32();
                for (int i = 0; i < cnt && ms.Position + 8 <= endPos; i++)
                    trackBoneNames.Add(pkg.GetName(br.ReadInt64()));
                ms.Position = endPos;
            }
            else
            {
                ms.Position += sz;
            }
        }

        _ = br.ReadSingle();
        _ = br.ReadUInt32();
        int numFrames = br.ReadInt32();
        float seqLen = br.ReadSingle();
        _ = br.ReadInt32();
        int numTracks = br.ReadInt32();
        if (seqLen <= 0f)
            seqLen = numFrames > 1 ? (numFrames - 1) / 60.0f : (1.0f / 60.0f);
        float frameDuration = numFrames > 1 ? seqLen / (numFrames - 1) : 0f;

        var descs = new (byte bone, byte flags, int keyCount)[numTracks];
        for (int i = 0; i < numTracks; i++)
        {
            byte bone = br.ReadByte();
            byte flags = br.ReadByte();
            ushort kcRaw = br.ReadUInt16();
            _ = br.ReadUInt32();
            descs[i] = (bone, flags, kcRaw & 0x7FFF);
        }

        var perBoneRot = new Dictionary<int, (float[] times, float[] vals)>();
        var perBoneTrans = new Dictionary<int, (float[] times, float[] vals)>();

        for (int i = 0; i < numTracks; i++)
        {
            var d = descs[i];
            int kc = d.keyCount;
            if (kc <= 0) continue;

            switch (d.flags)
            {
                case 0x04:
                {
                    var keys = new List<(float t, Quaternion q)>(kc);
                    for (int k = 0; k < kc; k++)
                    {
                        float qx = br.ReadSingle(), qy = br.ReadSingle(), qz = br.ReadSingle(), qw = br.ReadSingle();
                        uint f = br.ReadUInt32();
                        keys.Add((Math.Clamp(f * frameDuration, 0f, seqLen), Mk11Coords.UeQuatToGltf(new Quaternion(qx, qy, qz, qw))));
                    }
                    perBoneRot[d.bone] = FinalizeRot(keys);
                    break;
                }
                case 0x00:
                {
                    var keys = new List<(float t, Vector3 v)>(kc);
                    for (int k = 0; k < kc; k++)
                    {
                        float x = br.ReadSingle(), y = br.ReadSingle(), z = br.ReadSingle();
                        uint f = br.ReadUInt32();
                        keys.Add((Math.Clamp(f * frameDuration, 0f, seqLen), Mk11Coords.UePosToGltf(new Vector3(x, y, z))));
                    }
                    perBoneTrans[d.bone] = FinalizeVec3(keys);
                    break;
                }
                case 0x08:
                    ms.Position += kc * 16L;
                    break;
                case 0x10:
                {
                    var keys = new List<(float t, Vector3 v)>(kc);
                    for (int k = 0; k < kc; k++)
                    {
                        ushort f = br.ReadUInt16();
                        float x = br.ReadInt16() / 32.0f, y = br.ReadInt16() / 32.0f, z = br.ReadInt16() / 32.0f;
                        keys.Add((Math.Clamp(f * frameDuration, 0f, seqLen), Mk11Coords.UePosToGltf(new Vector3(x, y, z))));
                    }
                    perBoneTrans[d.bone] = FinalizeVec3(keys);
                    break;
                }
                case 0x14:
                {
                    var keys = new List<(float t, Quaternion q)>(kc);
                    for (int k = 0; k < kc; k++)
                    {
                        uint w0 = br.ReadUInt32();
                        ushort w1 = br.ReadUInt16();
                        ushort f = br.ReadUInt16();
                        float qx = S12(w0 & 0xFFFu) / 2048.0f;
                        float qy = S12((w0 >> 12) & 0xFFFu) / 2048.0f;
                        float qz = S12(((w0 >> 24) << 4) | (w1 & 0xFu)) / 2048.0f;
                        float qw = S12((uint)(w1 >> 4) & 0xFFFu) / 2048.0f;
                        keys.Add((Math.Clamp(f * frameDuration, 0f, seqLen), Mk11Coords.UeQuatToGltf(new Quaternion(qx, qy, qz, qw))));
                    }
                    perBoneRot[d.bone] = FinalizeRot(keys);
                    break;
                }
                case 0x18:
                    ms.Position += kc * 8L;
                    break;
                case 0x24:
                {
                    int pairs = (kc + 1) / 2;
                    var keys = new List<(float t, Quaternion q)>(kc);
                    for (int p = 0; p < pairs; p++)
                    {
                        uint w0 = br.ReadUInt32();
                        uint w1 = br.ReadUInt32();
                        uint w2 = br.ReadUInt32();
                        int idx0 = (int)((w1 >> 4) & 3u);
                        int f0 = (int)((w1 >> 6) & 0x3FFu);
                        var q0 = ReconstructSmallestThree(idx0, S12(w0 & 0xFFFu) / 2048f, S12((w0 >> 12) & 0xFFFu) / 2048f, S12(((w0 >> 24) << 4) | (w1 & 0xFu)) / 2048f);
                        keys.Add((Math.Clamp(f0 * frameDuration, 0f, seqLen), Mk11Coords.UeQuatToGltf(q0)));
                        if (keys.Count < kc)
                        {
                            int f1 = (int)((w1 >> 16) & 0x3FFu);
                            int idx1 = (int)((w1 >> 26) & 3u);
                            var q1 = ReconstructSmallestThree(idx1, S12(((w1 >> 28) << 8) | (w2 & 0xFFu)) / 2048f, S12((w2 >> 8) & 0xFFFu) / 2048f, S12((w2 >> 20) & 0xFFFu) / 2048f);
                            keys.Add((Math.Clamp(f1 * frameDuration, 0f, seqLen), Mk11Coords.UeQuatToGltf(q1)));
                        }
                    }
                    perBoneRot[d.bone] = FinalizeRot(keys);
                    break;
                }
                default:
                    throw new InvalidDataException($"Unsupported AnimSequence track flag 0x{d.flags:X2} in '{animName}'.");
            }
        }

        var tracks = new List<Mk11AnimTrack>();
        foreach (int b in perBoneRot.Keys.Union(perBoneTrans.Keys).OrderBy(x => x))
        {
            if (b < 0 || b >= trackBoneNames.Count) continue;
            string bn = trackBoneNames[b];
            if (string.IsNullOrWhiteSpace(bn) || bn == "None") continue;
            perBoneRot.TryGetValue(b, out var r);
            perBoneTrans.TryGetValue(b, out var t);
            tracks.Add(new Mk11AnimTrack(bn, r.times, r.vals, t.times, t.vals));
        }
        return new Mk11AnimClip(exp.ObjectName, seqLen, numFrames, tracks);
    }

    internal static Vector3 SampleVec3(float[]? times, float[]? vals, float t, Vector3 fallback)
    {
        if (times == null || vals == null || times.Length == 0) return fallback;
        if (t <= times[0]) return new Vector3(vals[0], vals[1], vals[2]);
        int n = times.Length;
        if (t >= times[n - 1])
        {
            int i = (n - 1) * 3;
            return new Vector3(vals[i], vals[i + 1], vals[i + 2]);
        }
        int lo = 0, hi = n - 1;
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) >> 1;
            if (times[mid] <= t) lo = mid; else hi = mid;
        }
        float dt = times[hi] - times[lo];
        float a = dt > 1e-6f ? (t - times[lo]) / dt : 0f;
        int i0 = lo * 3, i1 = hi * 3;
        return Vector3.Lerp(
            new Vector3(vals[i0], vals[i0 + 1], vals[i0 + 2]),
            new Vector3(vals[i1], vals[i1 + 1], vals[i1 + 2]),
            a);
    }

    internal static Quaternion SampleQuat(float[]? times, float[]? vals, float t, Quaternion fallback)
    {
        if (times == null || vals == null || times.Length == 0) return fallback;
        if (t <= times[0]) return Quaternion.Normalize(new Quaternion(vals[0], vals[1], vals[2], vals[3]));
        int n = times.Length;
        if (t >= times[n - 1])
        {
            int i = (n - 1) * 4;
            return Quaternion.Normalize(new Quaternion(vals[i], vals[i + 1], vals[i + 2], vals[i + 3]));
        }
        int lo = 0, hi = n - 1;
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) >> 1;
            if (times[mid] <= t) lo = mid; else hi = mid;
        }
        float dt = times[hi] - times[lo];
        float a = dt > 1e-6f ? (t - times[lo]) / dt : 0f;
        int i0 = lo * 4, i1 = hi * 4;
        var q0 = new Quaternion(vals[i0], vals[i0 + 1], vals[i0 + 2], vals[i0 + 3]);
        var q1 = new Quaternion(vals[i1], vals[i1 + 1], vals[i1 + 2], vals[i1 + 3]);
        return Quaternion.Normalize(Quaternion.Slerp(q0, q1, a));
    }

    private static float S12(uint v)
    {
        int s = (int)(v & 0xFFFu);
        if ((s & 0x800) != 0) s -= 4096;
        return s;
    }

    private static Quaternion ReconstructSmallestThree(int dropped, float c0, float c1, float c2)
    {
        float sum = c0 * c0 + c1 * c1 + c2 * c2;
        float d = sum < 1f ? MathF.Sqrt(1f - sum) : 0f;
        return dropped switch
        {
            0 => new Quaternion(d, c0, c1, c2),
            1 => new Quaternion(c0, d, c1, c2),
            2 => new Quaternion(c0, c1, d, c2),
            _ => new Quaternion(c0, c1, c2, d),
        };
    }

    private static (float[] times, float[] vals) FinalizeRot(List<(float t, Quaternion q)> keys)
    {
        var outT = new List<float>(keys.Count);
        var outV = new List<float>(keys.Count * 4);
        float lastT = -1f;
        Quaternion prev = Quaternion.Identity;
        foreach (var (t, rawQ) in keys)
        {
            if (outT.Count > 0 && t <= lastT + 1e-6f) continue;
            var q = rawQ;
            if (outT.Count > 0 && Quaternion.Dot(prev, q) < 0f) q = -q;
            outT.Add(t);
            outV.Add(q.X); outV.Add(q.Y); outV.Add(q.Z); outV.Add(q.W);
            lastT = t;
            prev = q;
        }
        return (outT.ToArray(), outV.ToArray());
    }

    private static (float[] times, float[] vals) FinalizeVec3(List<(float t, Vector3 v)> keys)
    {
        var outT = new List<float>(keys.Count);
        var outV = new List<float>(keys.Count * 3);
        float lastT = -1f;
        foreach (var (t, v) in keys)
        {
            if (outT.Count > 0 && t <= lastT + 1e-6f) continue;
            outT.Add(t);
            outV.Add(v.X); outV.Add(v.Y); outV.Add(v.Z);
            lastT = t;
        }
        return (outT.ToArray(), outV.ToArray());
    }
}

internal static class JadeMeshBuilder
{
    private static readonly HashSet<string> GlaiveBladeBones = new(StringComparer.Ordinal)
    {
        "CenterBlade_01", "CenterBlade_02",
        "LeftBlade_01", "LeftBlade_02",
        "RightBlade_01", "RightBlade_02",
    };

    // Calibrated directly against 16 shipped NRFW Halberds (2.888m-3.789m, grip shaft dia 4.9-6.5cm)
    // and 14 Spears (3.03-3.26m): 2.880m matches regalCleft (2.888m) & crimsonPoleaxe (3.022m) while keeping
    // symmetrical martial-arts Bo Staff balance (±1.440m) and fist-fitted 5.6cm grip flaring to 8.0cm tips.
    internal const float HeroicStaffTargetLength = 2.880f;
    internal const float HeroicStaffOrigLengthRef = 1.950f;
    internal const float HeroicStaffLengthScale = HeroicStaffTargetLength / HeroicStaffOrigLengthRef; // 1.4769231
    internal const float HeroicStaffBaseRadius = 0.028f;   // 0.056m grip diameter (matches official Halberds 4.9-5.7cm)
    internal const float HeroicStaffTipFlareCoeff = 0.425f; // 0.0798m (~8.0cm) flared tip diameter
    internal const float HeroicGlaiveTargetDiameter = 0.780f;
    internal const float HeroicGlaiveThicknessScaleY = 1.85f;

    /// <summary>
    /// Evaluates the Moon Studios top-down heroic Bo Staff radius profile Radius(Z') in meters.
    /// Grip zone (|u| <= 0.45) stays at BaseR=0.037m (0.074m dia); tips flare smoothly via smoothstep^1.5 to 0.052725m (0.10545m dia).
    /// </summary>
    internal static float EvalTargetStaffRadius(
        float zPrime,
        float halfLength = HeroicStaffTargetLength * 0.5f,
        float baseR = HeroicStaffBaseRadius,
        float tipFlareCoeff = HeroicStaffTipFlareCoeff)
    {
        float u = Math.Clamp(MathF.Abs(zPrime) / MathF.Max(halfLength, 1e-4f), 0f, 1f);
        float t = Math.Clamp((u - 0.45f) / 0.55f, 0f, 1f);
        float s = t * t * (3f - 2f * t);
        return baseR * (1f + tipFlareCoeff * MathF.Pow(s, 1.5f));
    }

    /// <summary>
    /// Converts a Bo Staff MK11 SkeletalMesh (~1.95m along Z) into Unity LH .jmesh with Moon Studios heroic proportions:
    /// symmetrical Z stretch to 2.550m around Z=0 (preserving mid-shaft grip coordinates) + non-linear flared radial profile
    /// that preserves original carved relief via smooth Rsrc(z) and recomputes analytical Jacobian inverse-transpose normals.
    /// </summary>
    internal static JadeMeshData BuildStaffMesh(
        Mk11SkeletalMeshData src,
        string[] surfaceSlotNames,
        float targetLengthMeters = HeroicStaffTargetLength,
        float baseRadiusMeters = HeroicStaffBaseRadius,
        float tipFlareCoeff = HeroicStaffTipFlareCoeff)
    {
        int n = src.Positions.Length;
        var rawPos = new Vector3[n];
        var rawNorm = new Vector3[n];
        float zMin = float.PositiveInfinity, zMax = float.NegativeInfinity;
        for (int i = 0; i < n; i++)
        {
            rawPos[i] = Mk11Coords.UePosToGltf(src.Positions[i]);
            rawNorm[i] = Mk11Coords.UeDirToGltf(src.Normals[i]);
            if (rawPos[i].Z < zMin) zMin = rawPos[i].Z;
            if (rawPos[i].Z > zMax) zMax = rawPos[i].Z;
        }

        float lengthScale = targetLengthMeters / HeroicStaffOrigLengthRef;
        float halfTargetLen = targetLengthMeters * 0.5f;
        float zSpan = MathF.Max(zMax - zMin, 1e-3f);

        // Compute smooth reference cross-section radius Rsrc(z) across 64 Z bins (75th percentile excludes cap poles & keeps carvings intact).
        const int numBins = 64;
        var binRadii = new List<float>[numBins];
        for (int b = 0; b < numBins; b++) binRadii[b] = new List<float>();

        var midRadii = new List<float>(n / 2);
        float halfOrigSpan = zSpan * 0.5f;
        for (int i = 0; i < n; i++)
        {
            float r = MathF.Sqrt(rawPos[i].X * rawPos[i].X + rawPos[i].Y * rawPos[i].Y);
            if (r < 0.002f) continue;
            if (MathF.Abs(rawPos[i].Z) <= halfOrigSpan * 0.45f)
                midRadii.Add(r);
            int bin = Math.Clamp((int)((rawPos[i].Z - zMin) / zSpan * numBins), 0, numBins - 1);
            binRadii[bin].Add(r);
        }

        float midShaftR = Percentile(midRadii, 0.75f, 0.018f);
        float minRefR = MathF.Max(0.006f, midShaftR * 0.70f);
        var refBins = new float[numBins];
        var binValid = new bool[numBins];
        for (int b = 0; b < numBins; b++)
        {
            if (binRadii[b].Count >= 4)
            {
                refBins[b] = MathF.Max(minRefR, Percentile(binRadii[b], 0.75f, midShaftR));
                binValid[b] = true;
            }
        }
        // Fill any sparse edge bins from nearest populated bin
        for (int b = 0; b < numBins; b++)
        {
            if (binValid[b]) continue;
            float fill = midShaftR;
            for (int d = 1; d < numBins; d++)
            {
                if (b - d >= 0 && binValid[b - d]) { fill = refBins[b - d]; break; }
                if (b + d < numBins && binValid[b + d]) { fill = refBins[b + d]; break; }
            }
            refBins[b] = fill;
        }
        // 4-pass [0.25, 0.50, 0.25] smoothing for C1 smooth Rsrc(z) and clean k'(z) derivative
        var tmpBins = new float[numBins];
        for (int pass = 0; pass < 4; pass++)
        {
            for (int b = 0; b < numBins; b++)
            {
                float l = refBins[Math.Max(0, b - 1)];
                float c = refBins[b];
                float r = refBins[Math.Min(numBins - 1, b + 1)];
                tmpBins[b] = 0.25f * l + 0.50f * c + 0.25f * r;
            }
            Array.Copy(tmpBins, refBins, numBins);
        }

        float EvalRsrc(float z)
        {
            float fBin = Math.Clamp((z - zMin) / zSpan * (numBins - 1), 0f, numBins - 1);
            int b0 = (int)fBin;
            int b1 = Math.Min(numBins - 1, b0 + 1);
            float frac = fBin - b0;
            return MathF.Max(minRefR, refBins[b0] + (refBins[b1] - refBins[b0]) * frac);
        }

        float EvalScaleK(float z)
        {
            float targetR = EvalTargetStaffRadius(z * lengthScale, halfTargetLen, baseRadiusMeters, tipFlareCoeff);
            return targetR / EvalRsrc(z);
        }

        var gltfPos = new Vector3[n];
        var gltfNorm = new Vector3[n];
        const float eps = 0.002f;
        for (int i = 0; i < n; i++)
        {
            float x = rawPos[i].X;
            float y = rawPos[i].Y;
            float z = rawPos[i].Z;
            float k = EvalScaleK(z);
            float dkdz = (EvalScaleK(z + eps) - EvalScaleK(z - eps)) / (2f * eps);

            gltfPos[i] = new Vector3(x * k, y * k, z * lengthScale);

            // Analytical inverse-transpose Jacobian normal:
            // F(x,y,z) = (k(z)*x, k(z)*y, L*z) => (J^-1)^T * n = (nx/k, ny/k, (nz - (k'/k)*(x*nx + y*ny))/L)
            float nx = rawNorm[i].X;
            float ny = rawNorm[i].Y;
            float nz = rawNorm[i].Z;
            var adjN = new Vector3(
                nx / k,
                ny / k,
                (nz - (dkdz / k) * (x * nx + y * ny)) / lengthScale);
            float nl = adjN.Length();
            gltfNorm[i] = nl > 1e-6f ? adjN / nl : Vector3.UnitY;
        }

        return FinalizeToUnityMesh(src.Name, gltfPos, gltfNorm, src.UVs, src.Indices, src.Sections, surfaceSlotNames);
    }

    private static float Percentile(List<float> values, float p, float fallback)
    {
        if (values.Count == 0) return fallback;
        values.Sort();
        int idx = Math.Clamp((int)MathF.Round((values.Count - 1) * p), 0, values.Count - 1);
        return values[idx];
    }

    /// <summary>
    /// Bakes Nav.Glaive_Spin_JAD_Glaive_A frame 0 onto a skinned Razor-Rang mesh to unfold all 3 blades,
    /// rotates +90° around Z so the 3-blade star lies flat in the horizontal XZ plane (spins around +Y in Unity),
    /// scales exact outer horizontal diameter to 0.780m from raw unscaled bounds + thickens Y by 1.85x,
    /// recomputes inverse-transpose normals, and converts into Unity LH .jmesh.
    /// </summary>
    internal static JadeMeshData BuildUnfoldedGlaiveMesh(
        Mk11SkeletalMeshData src,
        Mk11AnimClip glaiveSpinClip,
        string[] surfaceSlotNames,
        float targetHorizDiameterMeters = HeroicGlaiveTargetDiameter,
        float thicknessScaleY = HeroicGlaiveThicknessScaleY)
    {
        var sk = src.Skeleton;
        int nb = sk.BoneNames.Length;
        var bindM = new Matrix4x4[nb];
        var poseM = new Matrix4x4[nb];

        for (int i = 0; i < nb; i++)
        {
            string bn = sk.BoneNames[i];
            Vector3 bp = Mk11Coords.UePosToGltf(sk.LocalPositions[i]);
            Quaternion bq = Mk11Coords.UeQuatToGltf(sk.LocalRotations[i]);
            var localBind = Matrix4x4.CreateFromQuaternion(bq) * Matrix4x4.CreateTranslation(bp);
            int p = sk.ParentIndices[i];
            bool isRoot = i == 0 || p < 0 || p >= nb || p == i;
            bindM[i] = isRoot ? localBind : localBind * bindM[p];

            Vector3 pp = bp;
            Quaternion pq = bq;
            if (GlaiveBladeBones.Contains(bn))
            {
                var tr = glaiveSpinClip.FindTrack(bn);
                if (tr != null)
                {
                    if (tr.RotValues != null && tr.RotValues.Length >= 4)
                        pq = Quaternion.Normalize(new Quaternion(tr.RotValues[0], tr.RotValues[1], tr.RotValues[2], tr.RotValues[3]));
                    if (tr.TransValues != null && tr.TransValues.Length >= 3)
                        pp = new Vector3(tr.TransValues[0], tr.TransValues[1], tr.TransValues[2]);
                }
            }
            var localPose = Matrix4x4.CreateFromQuaternion(pq) * Matrix4x4.CreateTranslation(pp);
            poseM[i] = isRoot ? localPose : localPose * poseM[p];
        }

        var skinM = new Matrix4x4[nb];
        for (int i = 0; i < nb; i++)
        {
            if (!Matrix4x4.Invert(bindM[i], out var inv)) inv = Matrix4x4.Identity;
            skinM[i] = inv * poseM[i];
        }

        // Rotate +90° around Z in glTF RH so the YZ unfolded disc lies flat in XZ (thickness along Y).
        Matrix4x4 layFlat = Matrix4x4.CreateRotationZ(MathF.PI * 0.5f);

        int nv = src.Positions.Length;
        var rawPos = new Vector3[nv];
        var rawNorm = new Vector3[nv];
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        for (int v = 0; v < nv; v++)
        {
            Vector3 gp = Mk11Coords.UePosToGltf(src.Positions[v]);
            Vector3 gn = Mk11Coords.UeDirToGltf(src.Normals[v]);
            Vector3 outP = Vector3.Zero;
            Vector3 outN = Vector3.Zero;
            float wSum = 0f;
            for (int k = 0; k < 4; k++)
            {
                float w = src.Weights[v * 4 + k] / 255f;
                if (w <= 0f) continue;
                int bIdx = src.Joints[v * 4 + k];
                outP += Vector3.Transform(gp, skinM[bIdx]) * w;
                outN += Vector3.TransformNormal(gn, skinM[bIdx]) * w;
                wSum += w;
            }
            if (wSum <= 0f) { outP = gp; outN = gn; }
            outP = Vector3.Transform(outP, layFlat);
            outN = Vector3.TransformNormal(outN, layFlat);
            float nLen = outN.Length();
            rawPos[v] = outP;
            rawNorm[v] = nLen > 1e-6f ? outN / nLen : Vector3.UnitY;
            if (outP.X < minX) minX = outP.X;
            if (outP.X > maxX) maxX = outP.X;
            if (outP.Z < minZ) minZ = outP.Z;
            if (outP.Z > maxZ) maxZ = outP.Z;
        }

        // Compute exact XZ scale from raw unscaled unfolded diameter (never double-multiplied!).
        float rawHorizDiam = MathF.Max(maxX - minX, maxZ - minZ);
        float xzScale = targetHorizDiameterMeters / MathF.Max(rawHorizDiam, 1e-4f);
        float invXz = 1f / xzScale;
        float invY = 1f / MathF.Max(thicknessScaleY, 1e-4f);

        var gltfPos = new Vector3[nv];
        var gltfNorm = new Vector3[nv];
        for (int v = 0; v < nv; v++)
        {
            gltfPos[v] = new Vector3(rawPos[v].X * xzScale, rawPos[v].Y * thicknessScaleY, rawPos[v].Z * xzScale);
            var adjN = new Vector3(rawNorm[v].X * invXz, rawNorm[v].Y * invY, rawNorm[v].Z * invXz);
            float nLen = adjN.Length();
            gltfNorm[v] = nLen > 1e-6f ? adjN / nLen : Vector3.UnitY;
        }

        return FinalizeToUnityMesh(src.Name, gltfPos, gltfNorm, src.UVs, src.Indices, src.Sections, surfaceSlotNames);
    }

    private static JadeMeshData FinalizeToUnityMesh(
        string name,
        Vector3[] gltfPos,
        Vector3[] gltfNorm,
        Vector2[] uvs,
        ushort[] srcIndices,
        List<Mk11MeshSection> sections,
        string[] surfaceSlotNames)
    {
        int nv = gltfPos.Length;
        var positions = new Vec3[nv];
        var normals = new Vec3[nv];
        var uv0 = new Vec2[nv];

        for (int i = 0; i < nv; i++)
        {
            positions[i] = Mk11Coords.GltfToUnityPos(gltfPos[i]);
            normals[i] = Mk11Coords.GltfToUnityDir(gltfNorm[i]);
            // Flip V for Unity Texture2D (ImageConversion.LoadImage maps PNG row 0 to v = 1).
            uv0[i] = new Vec2(uvs[i].X, 1.0f - uvs[i].Y);
        }

        // Check winding alignment against vertex normals in Unity LH space:
        // In Unity LH, front-facing CW triangles satisfy dot(Cross(b-a, c-a), avgNormal) > 0.
        double windingScore = 0.0;
        foreach (var sec in sections)
        {
            for (int t = 0; t < sec.NumTriangles; t++)
            {
                int i0 = srcIndices[sec.BaseIndex + t * 3 + 0];
                int i1 = srcIndices[sec.BaseIndex + t * 3 + 1];
                int i2 = srcIndices[sec.BaseIndex + t * 3 + 2];
                var a = new Vector3(positions[i0].X, positions[i0].Y, positions[i0].Z);
                var b = new Vector3(positions[i1].X, positions[i1].Y, positions[i1].Z);
                var c = new Vector3(positions[i2].X, positions[i2].Y, positions[i2].Z);
                var face = Vector3.Cross(b - a, c - a);
                var avgN = new Vector3(
                    normals[i0].X + normals[i1].X + normals[i2].X,
                    normals[i0].Y + normals[i1].Y + normals[i2].Y,
                    normals[i0].Z + normals[i1].Z + normals[i2].Z);
                windingScore += Vector3.Dot(face, avgN);
            }
        }
        bool flipWinding = windingScore < 0.0;

        // Group sections by MaterialIndex into submeshes
        var submeshes = new List<JadeSubmeshData>(sections.Count);
        foreach (var sec in sections)
        {
            if (sec.NumTriangles <= 0) continue;
            string slot = sec.MaterialIndex >= 0 && sec.MaterialIndex < surfaceSlotNames.Length
                ? surfaceSlotNames[sec.MaterialIndex]
                : $"mat_{sec.MaterialIndex}";
            var idx = new int[sec.NumTriangles * 3];
            for (int t = 0; t < sec.NumTriangles; t++)
            {
                int a = srcIndices[sec.BaseIndex + t * 3 + 0];
                int b = srcIndices[sec.BaseIndex + t * 3 + 1];
                int c = srcIndices[sec.BaseIndex + t * 3 + 2];
                idx[t * 3 + 0] = a;
                idx[t * 3 + 1] = flipWinding ? c : b;
                idx[t * 3 + 2] = flipWinding ? b : c;
            }
            submeshes.Add(new JadeSubmeshData { MaterialSlot = slot, Indices = idx });
        }

        Vec4[] tangents = ComputeTangents(positions, normals, uv0, submeshes);
        return new JadeMeshData
        {
            Name = name,
            Bounds = Bounds3.FromPositions(positions),
            Positions = positions,
            Normals = normals,
            Tangents = tangents,
            Uv0 = uv0,
            Submeshes = submeshes.ToArray(),
        };
    }

    private static Vec4[] ComputeTangents(Vec3[] positions, Vec3[] normals, Vec2[] uv0, List<JadeSubmeshData> submeshes)
    {
        int nv = positions.Length;
        var tan1 = new Vector3[nv];
        var tan2 = new Vector3[nv];

        foreach (var sub in submeshes)
        {
            int[] idx = sub.Indices;
            for (int t = 0; t < idx.Length; t += 3)
            {
                int i1 = idx[t], i2 = idx[t + 1], i3 = idx[t + 2];
                var v1 = new Vector3(positions[i1].X, positions[i1].Y, positions[i1].Z);
                var v2 = new Vector3(positions[i2].X, positions[i2].Y, positions[i2].Z);
                var v3 = new Vector3(positions[i3].X, positions[i3].Y, positions[i3].Z);
                float x1 = v2.X - v1.X, x2 = v3.X - v1.X;
                float y1 = v2.Y - v1.Y, y2 = v3.Y - v1.Y;
                float z1 = v2.Z - v1.Z, z2 = v3.Z - v1.Z;
                float s1 = uv0[i2].X - uv0[i1].X, s2 = uv0[i3].X - uv0[i1].X;
                float t1 = uv0[i2].Y - uv0[i1].Y, t2 = uv0[i3].Y - uv0[i1].Y;
                float denom = s1 * t2 - s2 * t1;
                if (MathF.Abs(denom) < 1e-8f) continue;
                float r = 1f / denom;
                var sdir = new Vector3((t2 * x1 - t1 * x2) * r, (t2 * y1 - t1 * y2) * r, (t2 * z1 - t1 * z2) * r);
                var tdir = new Vector3((s1 * x2 - s2 * x1) * r, (s1 * y2 - s2 * y1) * r, (s1 * z2 - s2 * z1) * r);
                tan1[i1] += sdir; tan1[i2] += sdir; tan1[i3] += sdir;
                tan2[i1] += tdir; tan2[i2] += tdir; tan2[i3] += tdir;
            }
        }

        var tangents = new Vec4[nv];
        for (int i = 0; i < nv; i++)
        {
            var n = new Vector3(normals[i].X, normals[i].Y, normals[i].Z);
            var t = tan1[i];
            var ortho = t - n * Vector3.Dot(n, t);
            float len = ortho.Length();
            if (len > 1e-6f)
            {
                ortho /= len;
                float w = Vector3.Dot(Vector3.Cross(n, t), tan2[i]) < 0f ? -1f : 1f;
                tangents[i] = new Vec4(ortho.X, ortho.Y, ortho.Z, w);
            }
            else
            {
                var fallback = MathF.Abs(n.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
                var ft = Vector3.Normalize(Vector3.Cross(n, fallback));
                tangents[i] = new Vec4(ft.X, ft.Y, ft.Z, 1f);
            }
        }
        return tangents;
    }
}
