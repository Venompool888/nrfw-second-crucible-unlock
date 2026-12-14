#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace CerimStudio.Mk11;

internal sealed record GlbBuildResult(byte[] GlbBytes, Vector3 Min, Vector3 Max, int VertexCount, int TriangleCount);

internal static class GlbWriter
{
    internal static GlbBuildResult BuildWeaponGlb(
        Mk11SkeletalMeshData mesh,
        IReadOnlyList<BakedGltfTextures?> sectionTextures)
    {
        int nv = mesh.Positions.Length;
        var pos = new Vector3[nv];
        var norm = new Vector3[nv];
        var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);

        for (int i = 0; i < nv; i++)
        {
            var p = Mk11Coords.UePosToGltf(mesh.Positions[i]);
            var n = Mk11Coords.UeDirToGltf(mesh.Normals[i]);
            pos[i] = p;
            norm[i] = n;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (nv == 0)
        {
            min = Vector3.Zero;
            max = Vector3.Zero;
        }

        // In glTF RH (+X left, +Y up, +Z fwd), front-facing CCW triangles satisfy dot(Cross(b - a, c - a), avgN) > 0.
        double windingScore = 0.0;
        foreach (var sec in mesh.Sections)
        {
            for (int t = 0; t < sec.NumTriangles; t++)
            {
                int i0 = mesh.Indices[sec.BaseIndex + t * 3 + 0];
                int i1 = mesh.Indices[sec.BaseIndex + t * 3 + 1];
                int i2 = mesh.Indices[sec.BaseIndex + t * 3 + 2];
                if (i0 >= nv || i1 >= nv || i2 >= nv) continue;
                var face = Vector3.Cross(pos[i1] - pos[i0], pos[i2] - pos[i0]);
                var avgN = norm[i0] + norm[i1] + norm[i2];
                windingScore += Vector3.Dot(face, avgN);
            }
        }
        bool flipWinding = windingScore < 0.0;

        using var bin = new MemoryStream();
        var bufferViews = new List<object>();
        var accessors = new List<object>();
        var images = new List<object>();
        var textures = new List<object>();
        var materials = new List<object>();
        var primitives = new List<object>();

        int AppendBufferView(byte[] bytes, int? target = null)
        {
            while (bin.Position % 4 != 0) bin.WriteByte(0);
            int offset = (int)bin.Position;
            bin.Write(bytes, 0, bytes.Length);
            int idx = bufferViews.Count;
            if (target.HasValue)
                bufferViews.Add(new { buffer = 0, byteOffset = offset, byteLength = bytes.Length, target = target.Value });
            else
                bufferViews.Add(new { buffer = 0, byteOffset = offset, byteLength = bytes.Length });
            return idx;
        }

        // Write shared vertex streams
        var posBytes = new byte[nv * 12];
        var normBytes = new byte[nv * 12];
        var uvBytes = new byte[nv * 8];
        for (int i = 0; i < nv; i++)
        {
            Buffer.BlockCopy(BitConverter.GetBytes(pos[i].X), 0, posBytes, i * 12 + 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(pos[i].Y), 0, posBytes, i * 12 + 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(pos[i].Z), 0, posBytes, i * 12 + 8, 4);

            Buffer.BlockCopy(BitConverter.GetBytes(norm[i].X), 0, normBytes, i * 12 + 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(norm[i].Y), 0, normBytes, i * 12 + 4, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(norm[i].Z), 0, normBytes, i * 12 + 8, 4);

            Buffer.BlockCopy(BitConverter.GetBytes(mesh.UVs[i].X), 0, uvBytes, i * 8 + 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(mesh.UVs[i].Y), 0, uvBytes, i * 8 + 4, 4);
        }

        int posView = AppendBufferView(posBytes, 34962);
        int normView = AppendBufferView(normBytes, 34962);
        int uvView = AppendBufferView(uvBytes, 34962);

        int posAcc = accessors.Count;
        accessors.Add(new
        {
            bufferView = posView,
            componentType = 5126, // FLOAT
            count = nv,
            type = "VEC3",
            min = new[] { min.X, min.Y, min.Z },
            max = new[] { max.X, max.Y, max.Z },
        });
        int normAcc = accessors.Count;
        accessors.Add(new { bufferView = normView, componentType = 5126, count = nv, type = "VEC3" });
        int uvAcc = accessors.Count;
        accessors.Add(new { bufferView = uvView, componentType = 5126, count = nv, type = "VEC2" });

        int AddPngTexture(byte[] pngBytes)
        {
            int bv = AppendBufferView(pngBytes);
            int imgIdx = images.Count;
            images.Add(new { bufferView = bv, mimeType = "image/png" });
            int texIdx = textures.Count;
            textures.Add(new { sampler = 0, source = imgIdx });
            return texIdx;
        }

        var matCache = new Dictionary<int, int>();
        int totalTris = 0;

        for (int s = 0; s < mesh.Sections.Count; s++)
        {
            var sec = mesh.Sections[s];
            if (sec.NumTriangles <= 0) continue;
            totalTris += sec.NumTriangles;

            int idxCount = sec.NumTriangles * 3;
            var idxBytes = new byte[idxCount * 2];
            for (int t = 0; t < sec.NumTriangles; t++)
            {
                ushort a = mesh.Indices[sec.BaseIndex + t * 3 + 0];
                ushort b = mesh.Indices[sec.BaseIndex + t * 3 + 1];
                ushort c = mesh.Indices[sec.BaseIndex + t * 3 + 2];
                ushort bOut = flipWinding ? c : b;
                ushort cOut = flipWinding ? b : c;
                Buffer.BlockCopy(BitConverter.GetBytes(a), 0, idxBytes, (t * 3 + 0) * 2, 2);
                Buffer.BlockCopy(BitConverter.GetBytes(bOut), 0, idxBytes, (t * 3 + 1) * 2, 2);
                Buffer.BlockCopy(BitConverter.GetBytes(cOut), 0, idxBytes, (t * 3 + 2) * 2, 2);
            }

            int idxView = AppendBufferView(idxBytes, 34963);
            int idxAcc = accessors.Count;
            accessors.Add(new { bufferView = idxView, componentType = 5123, count = idxCount, type = "SCALAR" });

            int matKey = sec.MaterialIndex;
            if (!matCache.TryGetValue(matKey, out int matIdx))
            {
                BakedGltfTextures? tex = matKey >= 0 && matKey < sectionTextures.Count ? sectionTextures[matKey] : null;
                string matName = matKey >= 0 && matKey < mesh.MaterialNames.Count ? mesh.MaterialNames[matKey] : $"mat_{matKey}";
                var matObj = new Dictionary<string, object>
                {
                    ["name"] = matName,
                    ["doubleSided"] = true,
                };
                var pbr = new Dictionary<string, object>();
                if (tex?.BaseColorPng != null)
                {
                    pbr["baseColorTexture"] = new { index = AddPngTexture(tex.BaseColorPng) };
                }
                else
                {
                    pbr["baseColorFactor"] = new[] { 0.72, 0.74, 0.78, 1.0 };
                }
                if (tex?.MetallicRoughnessPng != null)
                {
                    int mrTex = AddPngTexture(tex.MetallicRoughnessPng);
                    pbr["metallicRoughnessTexture"] = new { index = mrTex };
                    pbr["metallicFactor"] = 1.0;
                    pbr["roughnessFactor"] = 1.0;
                    matObj["occlusionTexture"] = new { index = mrTex, strength = 0.85 };
                }
                else
                {
                    pbr["metallicFactor"] = 0.5;
                    pbr["roughnessFactor"] = 0.45;
                }
                matObj["pbrMetallicRoughness"] = pbr;
                if (tex?.NormalPng != null)
                    matObj["normalTexture"] = new { index = AddPngTexture(tex.NormalPng) };
                if (tex?.EmissivePng != null && tex.EmissiveFactor > 0f)
                {
                    matObj["emissiveTexture"] = new { index = AddPngTexture(tex.EmissivePng) };
                    matObj["emissiveFactor"] = new[] { 1.0, 1.0, 1.0 };
                }

                matIdx = materials.Count;
                materials.Add(matObj);
                matCache[matKey] = matIdx;
            }

            primitives.Add(new
            {
                attributes = new
                {
                    POSITION = posAcc,
                    NORMAL = normAcc,
                    TEXCOORD_0 = uvAcc,
                },
                indices = idxAcc,
                material = matIdx,
            });
        }

        if (primitives.Count == 0)
        {
            materials.Add(new { name = "empty", doubleSided = true });
            primitives.Add(new { attributes = new { POSITION = posAcc, NORMAL = normAcc, TEXCOORD_0 = uvAcc }, material = 0 });
        }

        while (bin.Position % 4 != 0) bin.WriteByte(0);
        byte[] binBytes = bin.ToArray();

        var gltf = new Dictionary<string, object>
        {
            ["asset"] = new { version = "2.0", generator = "CerimStudio-Mk11Exporter" },
            ["scene"] = 0,
            ["scenes"] = new[] { new { nodes = new[] { 0 } } },
            ["nodes"] = new[] { new { name = mesh.Name, mesh = 0 } },
            ["meshes"] = new[] { new { name = mesh.Name, primitives } },
            ["materials"] = materials,
            ["buffers"] = new[] { new { byteLength = binBytes.Length } },
            ["bufferViews"] = bufferViews,
            ["accessors"] = accessors,
        };
        if (textures.Count > 0)
        {
            gltf["samplers"] = new[] { new { magFilter = 9729, minFilter = 9987, wrapS = 10497, wrapT = 10497 } };
            gltf["images"] = images;
            gltf["textures"] = textures;
        }

        string jsonText = JsonSerializer.Serialize(gltf);
        byte[] jsonRaw = Encoding.UTF8.GetBytes(jsonText);
        int jsonPad = (4 - (jsonRaw.Length % 4)) % 4;
        var jsonChunk = new byte[jsonRaw.Length + jsonPad];
        Buffer.BlockCopy(jsonRaw, 0, jsonChunk, 0, jsonRaw.Length);
        for (int i = jsonRaw.Length; i < jsonChunk.Length; i++) jsonChunk[i] = 0x20;

        uint totalLen = (uint)(12 + 8 + jsonChunk.Length + 8 + binBytes.Length);
        using var outMs = new MemoryStream((int)totalLen);
        using var bw = new BinaryWriter(outMs);
        bw.Write(0x46546C67u); // "glTF"
        bw.Write(2u);
        bw.Write(totalLen);
        bw.Write((uint)jsonChunk.Length);
        bw.Write(0x4E4F534Au); // "JSON"
        bw.Write(jsonChunk);
        bw.Write((uint)binBytes.Length);
        bw.Write(0x004E4942u); // "BIN\0"
        bw.Write(binBytes);

        return new GlbBuildResult(outMs.ToArray(), min, max, nv, totalTris);
    }
}
