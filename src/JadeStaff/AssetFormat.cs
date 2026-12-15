#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NRFWJadeStaff
{
    // Pure managed, zero Unity/Il2Cpp dependency binary & JSON asset contract shared by:
    // - src/JadeStaff (runtime plugin loader)
    // - tools/JadeStaffAssetPacker (offline external asset converter)
    // - tests/JadeStaffTests (pure managed verification)
    //
    // Coordinate convention: Unity left-handed (+X right, +Y up, +Z forward, meters, xyzw unit quaternions).

    internal readonly record struct Vec2(float X, float Y)
    {
        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y);
    }

    internal readonly record struct Vec3(float X, float Y, float Z)
    {
        internal static readonly Vec3 Zero = new(0f, 0f, 0f);
        internal static readonly Vec3 One = new(1f, 1f, 1f);

        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);

        internal static Vec3 Lerp(Vec3 a, Vec3 b, float t) =>
            new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
    }

    internal readonly record struct Vec4(float X, float Y, float Z, float W)
    {
        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z) && float.IsFinite(W);
    }

    internal readonly record struct Quat(float X, float Y, float Z, float W)
    {
        internal static readonly Quat Identity = new(0f, 0f, 0f, 1f);

        internal float LengthSquared => X * X + Y * Y + Z * Z + W * W;
        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z) && float.IsFinite(W);

        internal Quat Normalized()
        {
            float lenSq = LengthSquared;
            if (!float.IsFinite(lenSq) || lenSq <= 1e-12f)
                return Identity;
            float inv = 1f / MathF.Sqrt(lenSq);
            return new Quat(X * inv, Y * inv, Z * inv, W * inv);
        }

        internal static Quat Slerp(Quat a, Quat b, float t)
        {
            float dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            float bx = b.X, by = b.Y, bz = b.Z, bw = b.W;
            if (dot < 0f)
            {
                dot = -dot;
                bx = -bx;
                by = -by;
                bz = -bz;
                bw = -bw;
            }

            if (dot > 0.9995f)
            {
                return new Quat(
                    a.X + (bx - a.X) * t,
                    a.Y + (by - a.Y) * t,
                    a.Z + (bz - a.Z) * t,
                    a.W + (bw - a.W) * t).Normalized();
            }

            float theta0 = MathF.Acos(Math.Clamp(dot, -1f, 1f));
            float sinTheta0 = MathF.Sin(theta0);
            float s0 = MathF.Sin((1f - t) * theta0) / sinTheta0;
            float s1 = MathF.Sin(t * theta0) / sinTheta0;
            return new Quat(
                s0 * a.X + s1 * bx,
                s0 * a.Y + s1 * by,
                s0 * a.Z + s1 * bz,
                s0 * a.W + s1 * bw).Normalized();
        }
    }

    internal readonly record struct Bounds3(Vec3 Min, Vec3 Max)
    {
        internal Vec3 Center => new((Min.X + Max.X) * 0.5f, (Min.Y + Max.Y) * 0.5f, (Min.Z + Max.Z) * 0.5f);
        internal Vec3 Size => new(Max.X - Min.X, Max.Y - Min.Y, Max.Z - Min.Z);
        internal bool IsValid =>
            Min.IsFinite && Max.IsFinite &&
            Min.X <= Max.X && Min.Y <= Max.Y && Min.Z <= Max.Z;

        internal static Bounds3 FromPositions(ReadOnlySpan<Vec3> positions)
        {
            if (positions.Length == 0)
                return new Bounds3(Vec3.Zero, Vec3.Zero);
            float minX = positions[0].X, minY = positions[0].Y, minZ = positions[0].Z;
            float maxX = minX, maxY = minY, maxZ = minZ;
            for (int i = 1; i < positions.Length; ++i)
            {
                Vec3 p = positions[i];
                if (p.X < minX) minX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Z < minZ) minZ = p.Z;
                if (p.X > maxX) maxX = p.X;
                if (p.Y > maxY) maxY = p.Y;
                if (p.Z > maxZ) maxZ = p.Z;
            }
            return new Bounds3(new Vec3(minX, minY, minZ), new Vec3(maxX, maxY, maxZ));
        }
    }

    // ---- .jmesh (Static Multi-Submesh Geometry) -----------------------------------------------

    [Flags]
    internal enum JadeMeshFlags : ushort
    {
        None = 0,
        HasNormals = 1 << 0,
        HasTangents = 1 << 1,
        HasUv0 = 1 << 2,
        HasColors = 1 << 3,
    }

    internal sealed class JadeSubmeshData
    {
        public string MaterialSlot { get; init; } = "";
        public int[] Indices { get; init; } = Array.Empty<int>();
    }

    internal sealed class JadeMeshData
    {
        public string Name { get; init; } = "";
        public Bounds3 Bounds { get; init; }
        public Vec3[] Positions { get; init; } = Array.Empty<Vec3>();
        public Vec3[]? Normals { get; init; }
        public Vec4[]? Tangents { get; init; }
        public Vec2[]? Uv0 { get; init; }
        public uint[]? ColorsRgba { get; init; }
        public JadeSubmeshData[] Submeshes { get; init; } = Array.Empty<JadeSubmeshData>();
    }

    internal static class JadeMeshFormat
    {
        internal const uint Magic = 0x314D444Au; // "JDM1"
        internal const ushort FormatVersion = 1;
        internal const int MaxVertices = 250_000;
        internal const int MaxSubmeshes = 64;
        internal const int MaxIndicesPerSubmesh = 1_500_000;

        internal static void WriteFile(string path, JadeMeshData mesh)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            using var fs = File.Create(path);
            Write(fs, mesh);
        }

        internal static JadeMeshData ReadFile(string path)
        {
            using var fs = File.OpenRead(path);
            return Read(fs);
        }

        internal static void Write(Stream stream, JadeMeshData mesh)
        {
            Validate(mesh);

            JadeMeshFlags flags = JadeMeshFlags.None;
            if (mesh.Normals != null) flags |= JadeMeshFlags.HasNormals;
            if (mesh.Tangents != null) flags |= JadeMeshFlags.HasTangents;
            if (mesh.Uv0 != null) flags |= JadeMeshFlags.HasUv0;
            if (mesh.ColorsRgba != null) flags |= JadeMeshFlags.HasColors;

            using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            w.Write(Magic);
            w.Write(FormatVersion);
            w.Write((ushort)flags);
            WriteUtf8(w, mesh.Name);
            WriteVec3(w, mesh.Bounds.Min);
            WriteVec3(w, mesh.Bounds.Max);

            int vCount = mesh.Positions.Length;
            w.Write(vCount);
            for (int i = 0; i < vCount; ++i)
                WriteVec3(w, mesh.Positions[i]);

            if (mesh.Normals != null)
            {
                for (int i = 0; i < vCount; ++i)
                    WriteVec3(w, mesh.Normals[i]);
            }

            if (mesh.Tangents != null)
            {
                for (int i = 0; i < vCount; ++i)
                    WriteVec4(w, mesh.Tangents[i]);
            }

            if (mesh.Uv0 != null)
            {
                for (int i = 0; i < vCount; ++i)
                    WriteVec2(w, mesh.Uv0[i]);
            }

            if (mesh.ColorsRgba != null)
            {
                for (int i = 0; i < vCount; ++i)
                    w.Write(mesh.ColorsRgba[i]);
            }

            w.Write(mesh.Submeshes.Length);
            for (int s = 0; s < mesh.Submeshes.Length; ++s)
            {
                JadeSubmeshData sub = mesh.Submeshes[s];
                WriteUtf8(w, sub.MaterialSlot);
                w.Write(sub.Indices.Length);
                for (int k = 0; k < sub.Indices.Length; ++k)
                    w.Write(sub.Indices[k]);
            }
        }

        internal static JadeMeshData Read(Stream stream)
        {
            using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            uint magic = r.ReadUInt32();
            if (magic != Magic)
                throw new InvalidDataException("Invalid .jmesh magic.");

            ushort version = r.ReadUInt16();
            if (version != FormatVersion)
                throw new InvalidDataException("Unsupported .jmesh version: " + version);

            var flags = (JadeMeshFlags)r.ReadUInt16();
            string name = ReadUtf8(r, 256);
            var bounds = new Bounds3(ReadVec3(r), ReadVec3(r));
            if (!bounds.IsValid)
                throw new InvalidDataException("Invalid .jmesh bounds.");

            int vCount = r.ReadInt32();
            if (vCount <= 0 || vCount > MaxVertices)
                throw new InvalidDataException("Invalid .jmesh vertex count: " + vCount);

            var positions = new Vec3[vCount];
            for (int i = 0; i < vCount; ++i)
                positions[i] = ReadVec3(r);

            Vec3[]? normals = null;
            if ((flags & JadeMeshFlags.HasNormals) != 0)
            {
                normals = new Vec3[vCount];
                for (int i = 0; i < vCount; ++i)
                    normals[i] = ReadVec3(r);
            }

            Vec4[]? tangents = null;
            if ((flags & JadeMeshFlags.HasTangents) != 0)
            {
                tangents = new Vec4[vCount];
                for (int i = 0; i < vCount; ++i)
                    tangents[i] = ReadVec4(r);
            }

            Vec2[]? uv0 = null;
            if ((flags & JadeMeshFlags.HasUv0) != 0)
            {
                uv0 = new Vec2[vCount];
                for (int i = 0; i < vCount; ++i)
                    uv0[i] = ReadVec2(r);
            }

            uint[]? colors = null;
            if ((flags & JadeMeshFlags.HasColors) != 0)
            {
                colors = new uint[vCount];
                for (int i = 0; i < vCount; ++i)
                    colors[i] = r.ReadUInt32();
            }

            int subCount = r.ReadInt32();
            if (subCount <= 0 || subCount > MaxSubmeshes)
                throw new InvalidDataException("Invalid .jmesh submesh count: " + subCount);

            var submeshes = new JadeSubmeshData[subCount];
            for (int s = 0; s < subCount; ++s)
            {
                string slot = ReadUtf8(r, 256);
                int iCount = r.ReadInt32();
                if (iCount <= 0 || iCount > MaxIndicesPerSubmesh || (iCount % 3) != 0)
                    throw new InvalidDataException("Invalid .jmesh submesh index count: " + iCount);

                var indices = new int[iCount];
                for (int k = 0; k < iCount; ++k)
                {
                    int idx = r.ReadInt32();
                    if (idx < 0 || idx >= vCount)
                        throw new InvalidDataException("Out-of-range .jmesh vertex index: " + idx);
                    indices[k] = idx;
                }
                submeshes[s] = new JadeSubmeshData { MaterialSlot = slot, Indices = indices };
            }

            if (stream.CanSeek && stream.Position != stream.Length)
                throw new InvalidDataException("Trailing bytes in .jmesh stream.");

            return new JadeMeshData
            {
                Name = name,
                Bounds = bounds,
                Positions = positions,
                Normals = normals,
                Tangents = tangents,
                Uv0 = uv0,
                ColorsRgba = colors,
                Submeshes = submeshes,
            };
        }

        internal static void Validate(JadeMeshData mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (mesh.Positions == null || mesh.Positions.Length == 0 || mesh.Positions.Length > MaxVertices)
                throw new InvalidDataException("Invalid vertex count.");
            int vCount = mesh.Positions.Length;
            if (!mesh.Bounds.IsValid)
                throw new InvalidDataException("Invalid mesh bounds.");
            for (int i = 0; i < vCount; ++i)
                if (!mesh.Positions[i].IsFinite) throw new InvalidDataException("Non-finite vertex position.");
            if (mesh.Normals != null)
            {
                if (mesh.Normals.Length != vCount) throw new InvalidDataException("Normal count mismatch.");
                for (int i = 0; i < vCount; ++i)
                    if (!mesh.Normals[i].IsFinite) throw new InvalidDataException("Non-finite normal.");
            }
            if (mesh.Tangents != null)
            {
                if (mesh.Tangents.Length != vCount) throw new InvalidDataException("Tangent count mismatch.");
                for (int i = 0; i < vCount; ++i)
                    if (!mesh.Tangents[i].IsFinite) throw new InvalidDataException("Non-finite tangent.");
            }
            if (mesh.Uv0 != null)
            {
                if (mesh.Uv0.Length != vCount) throw new InvalidDataException("UV0 count mismatch.");
                for (int i = 0; i < vCount; ++i)
                    if (!mesh.Uv0[i].IsFinite) throw new InvalidDataException("Non-finite UV0.");
            }
            if (mesh.ColorsRgba != null && mesh.ColorsRgba.Length != vCount)
                throw new InvalidDataException("Color count mismatch.");
            if (mesh.Submeshes == null || mesh.Submeshes.Length == 0 || mesh.Submeshes.Length > MaxSubmeshes)
                throw new InvalidDataException("Invalid submesh count.");
            for (int s = 0; s < mesh.Submeshes.Length; ++s)
            {
                var sub = mesh.Submeshes[s] ?? throw new InvalidDataException("Null submesh.");
                if (sub.Indices == null || sub.Indices.Length == 0 || (sub.Indices.Length % 3) != 0)
                    throw new InvalidDataException("Invalid submesh index array.");
                for (int k = 0; k < sub.Indices.Length; ++k)
                {
                    int idx = sub.Indices[k];
                    if (idx < 0 || idx >= vCount)
                        throw new InvalidDataException("Out-of-range submesh index.");
                }
            }
        }

        private static void WriteUtf8(BinaryWriter w, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? "");
            if (bytes.Length > ushort.MaxValue)
                throw new InvalidDataException("String too long.");
            w.Write((ushort)bytes.Length);
            w.Write(bytes);
        }

        private static string ReadUtf8(BinaryReader r, int maxBytes)
        {
            ushort len = r.ReadUInt16();
            if (len > maxBytes)
                throw new InvalidDataException("String exceeds limit: " + len);
            byte[] bytes = r.ReadBytes(len);
            if (bytes.Length != len)
                throw new EndOfStreamException("Truncated UTF-8 string.");
            return Encoding.UTF8.GetString(bytes);
        }

        private static void WriteVec2(BinaryWriter w, Vec2 v) { w.Write(v.X); w.Write(v.Y); }
        private static void WriteVec3(BinaryWriter w, Vec3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        private static void WriteVec4(BinaryWriter w, Vec4 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); }

        private static Vec2 ReadVec2(BinaryReader r)
        {
            var v = new Vec2(r.ReadSingle(), r.ReadSingle());
            if (!v.IsFinite) throw new InvalidDataException("Non-finite Vec2.");
            return v;
        }

        private static Vec3 ReadVec3(BinaryReader r)
        {
            var v = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            if (!v.IsFinite) throw new InvalidDataException("Non-finite Vec3.");
            return v;
        }

        private static Vec4 ReadVec4(BinaryReader r)
        {
            var v = new Vec4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            if (!v.IsFinite) throw new InvalidDataException("Non-finite Vec4.");
            return v;
        }
    }

    // ---- .jmotion (60Hz Retargeted Cerim Rig + 6DoF Weapon Track + Keyframe Events) -----------

    [Flags]
    internal enum JadeMotionFlags : ushort
    {
        None = 0,
        HasRootMotion = 1 << 0,
        HasWeaponTrack = 1 << 1,
    }

    internal enum JadeMotionEventKind : ushort
    {
        HitStart = 1,
        HitEnd = 2,
        ComboWindowStart = 3,
        ComboWindowEnd = 4,
        CancelWindowStart = 5,
        ProjectileSpawn = 6,
        ProjectileOrbitEnd = 7,
        ProjectileRelease = 8,
        HoldBranchCheck = 9,
        AudioCue = 10,
        VfxCue = 11,
        Custom = 100,
    }

    internal readonly record struct WeaponPose6DoF(Vec3 LocalPosition, Quat LocalRotation, Vec3 LocalScale, bool Visible)
    {
        internal static readonly WeaponPose6DoF Hidden = new(Vec3.Zero, Quat.Identity, Vec3.One, false);

        internal static WeaponPose6DoF Lerp(WeaponPose6DoF a, WeaponPose6DoF b, float t) =>
            new(
                Vec3.Lerp(a.LocalPosition, b.LocalPosition, t),
                Quat.Slerp(a.LocalRotation, b.LocalRotation, t),
                Vec3.Lerp(a.LocalScale, b.LocalScale, t),
                t < 0.5f ? a.Visible : b.Visible);
    }

    internal sealed record JadeMotionEvent(int Frame, JadeMotionEventKind Kind, int SubId, float Value, string Tag);

    internal sealed class JadeMotionClip
    {
        // Runtime-only Studio overlay. The legacy .jmotion wire format stays unchanged.
        internal JadeActionTimingSpec? StudioTiming { get; init; }
        internal bool TwoHandedRecovery { get; init; }
        public string ClipId { get; init; } = "";
        public float FrameRate { get; init; } = 60f;
        public int FrameCount { get; init; }
        public string[] BoneNames { get; init; } = Array.Empty<string>();

        // Length == FrameCount when present (root displacement in meters & yaw delta in degrees, Unity LH space).
        public Vec3[] RootPosition { get; init; } = Array.Empty<Vec3>();
        public float[] RootYawDeg { get; init; } = Array.Empty<float>();

        // Length == FrameCount: BoneNames[0] (hips) localPosition under root_JNT.
        public Vec3[] HipsLocalPosition { get; init; } = Array.Empty<Vec3>();

        // Flat length == FrameCount * BoneNames.Length: bone localRotation (Unity LH xyzw unit quaternion).
        public Quat[] BoneLocalRotations { get; init; } = Array.Empty<Quat>();

        // Optional length == FrameCount: 6DoF weapon transform relative to root_JNT.
        public WeaponPose6DoF[] WeaponTrack { get; init; } = Array.Empty<WeaponPose6DoF>();

        public JadeMotionEvent[] Events { get; init; } = Array.Empty<JadeMotionEvent>();

        internal float DurationSeconds => FrameCount <= 1 || FrameRate <= 0f ? 0f : (FrameCount - 1) / FrameRate;
        internal bool HasRootMotion => RootPosition.Length == FrameCount && RootYawDeg.Length == FrameCount;
        internal bool HasWeaponTrack => WeaponTrack.Length == FrameCount;

        internal void Sample(
            float seconds,
            Quat[] outBoneRotations,
            out Vec3 outHipsLocalPosition,
            out Vec3 outRootPosition,
            out float outRootYawDeg,
            out WeaponPose6DoF outWeaponPose)
        {
            int boneCount = BoneNames.Length;
            if (outBoneRotations == null || outBoneRotations.Length < boneCount)
                throw new ArgumentException("Output rotation buffer too small.", nameof(outBoneRotations));

            float clampedSec = Math.Clamp(seconds, 0f, DurationSeconds);
            float sample = FrameCount <= 1 ? 0f : clampedSec * FrameRate;
            int a = FrameCount <= 1 ? 0 : Math.Clamp((int)sample, 0, FrameCount - 2);
            int b = FrameCount <= 1 ? 0 : a + 1;
            float f = FrameCount <= 1 ? 0f : Math.Clamp(sample - a, 0f, 1f);

            int baseA = a * boneCount;
            int baseB = b * boneCount;
            for (int j = 0; j < boneCount; ++j)
                outBoneRotations[j] = Quat.Slerp(BoneLocalRotations[baseA + j], BoneLocalRotations[baseB + j], f);

            outHipsLocalPosition = Vec3.Lerp(HipsLocalPosition[a], HipsLocalPosition[b], f);

            if (HasRootMotion)
            {
                outRootPosition = Vec3.Lerp(RootPosition[a], RootPosition[b], f);
                outRootYawDeg = RootYawDeg[a] + (RootYawDeg[b] - RootYawDeg[a]) * f;
            }
            else
            {
                outRootPosition = Vec3.Zero;
                outRootYawDeg = 0f;
            }

            outWeaponPose = HasWeaponTrack
                ? WeaponPose6DoF.Lerp(WeaponTrack[a], WeaponTrack[b], f)
                : WeaponPose6DoF.Hidden;
        }
    }

    internal static class JadeMotionFormat
    {
        internal const uint Magic = 0x3141444Au; // "JDA1"
        internal const ushort FormatVersion = 1;
        internal const int MaxFrames = 18_000;
        internal const int MaxBones = 256;
        internal const int MaxEvents = 2048;

        internal static void WriteFile(string path, JadeMotionClip clip)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            using var fs = File.Create(path);
            Write(fs, clip);
        }

        internal static JadeMotionClip ReadFile(string path)
        {
            using var fs = File.OpenRead(path);
            return Read(fs);
        }

        internal static void Write(Stream stream, JadeMotionClip clip)
        {
            Validate(clip);

            JadeMotionFlags flags = JadeMotionFlags.None;
            if (clip.HasRootMotion) flags |= JadeMotionFlags.HasRootMotion;
            if (clip.HasWeaponTrack) flags |= JadeMotionFlags.HasWeaponTrack;

            using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
            w.Write(Magic);
            w.Write(FormatVersion);
            w.Write((ushort)flags);
            WriteUtf8(w, clip.ClipId);
            w.Write(clip.FrameRate);
            w.Write(clip.FrameCount);
            w.Write((ushort)clip.BoneNames.Length);

            for (int j = 0; j < clip.BoneNames.Length; ++j)
                WriteUtf8(w, clip.BoneNames[j]);

            for (int i = 0; i < clip.FrameCount; ++i)
                WriteVec3(w, clip.HipsLocalPosition[i]);

            for (int i = 0; i < clip.BoneLocalRotations.Length; ++i)
                WriteQuat(w, clip.BoneLocalRotations[i].Normalized());

            if (clip.HasRootMotion)
            {
                for (int i = 0; i < clip.FrameCount; ++i)
                {
                    WriteVec3(w, clip.RootPosition[i]);
                    w.Write(clip.RootYawDeg[i]);
                }
            }

            if (clip.HasWeaponTrack)
            {
                for (int i = 0; i < clip.FrameCount; ++i)
                {
                    WeaponPose6DoF wp = clip.WeaponTrack[i];
                    WriteVec3(w, wp.LocalPosition);
                    WriteQuat(w, wp.LocalRotation.Normalized());
                    WriteVec3(w, wp.LocalScale);
                    w.Write(wp.Visible ? (byte)1 : (byte)0);
                }
            }

            w.Write(clip.Events.Length);
            for (int e = 0; e < clip.Events.Length; ++e)
            {
                JadeMotionEvent ev = clip.Events[e];
                w.Write(ev.Frame);
                w.Write((ushort)ev.Kind);
                w.Write(ev.SubId);
                w.Write(ev.Value);
                WriteUtf8(w, ev.Tag);
            }
        }

        internal static JadeMotionClip Read(Stream stream)
        {
            using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            uint magic = r.ReadUInt32();
            if (magic != Magic)
                throw new InvalidDataException("Invalid .jmotion magic.");

            ushort version = r.ReadUInt16();
            if (version != FormatVersion)
                throw new InvalidDataException("Unsupported .jmotion version: " + version);

            var flags = (JadeMotionFlags)r.ReadUInt16();
            string clipId = ReadUtf8(r, 256);
            float frameRate = r.ReadSingle();
            if (!float.IsFinite(frameRate) || frameRate <= 0f || frameRate > 240f)
                throw new InvalidDataException("Invalid .jmotion frameRate: " + frameRate);

            int frameCount = r.ReadInt32();
            if (frameCount <= 0 || frameCount > MaxFrames)
                throw new InvalidDataException("Invalid .jmotion frameCount: " + frameCount);

            ushort boneCount = r.ReadUInt16();
            if (boneCount == 0 || boneCount > MaxBones)
                throw new InvalidDataException("Invalid .jmotion boneCount: " + boneCount);

            var bones = new string[boneCount];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int j = 0; j < boneCount; ++j)
            {
                string bn = ReadUtf8(r, 256);
                if (string.IsNullOrWhiteSpace(bn) || !seen.Add(bn))
                    throw new InvalidDataException("Invalid or duplicate bone name: " + bn);
                bones[j] = bn;
            }

            var hips = new Vec3[frameCount];
            for (int i = 0; i < frameCount; ++i)
                hips[i] = ReadVec3(r);

            var rotations = new Quat[frameCount * boneCount];
            for (int i = 0; i < rotations.Length; ++i)
                rotations[i] = ReadUnitQuat(r);

            Vec3[] rootPos = Array.Empty<Vec3>();
            float[] rootYaw = Array.Empty<float>();
            if ((flags & JadeMotionFlags.HasRootMotion) != 0)
            {
                rootPos = new Vec3[frameCount];
                rootYaw = new float[frameCount];
                for (int i = 0; i < frameCount; ++i)
                {
                    rootPos[i] = ReadVec3(r);
                    float yaw = r.ReadSingle();
                    if (!float.IsFinite(yaw))
                        throw new InvalidDataException("Non-finite root yaw.");
                    rootYaw[i] = yaw;
                }
            }

            WeaponPose6DoF[] weaponTrack = Array.Empty<WeaponPose6DoF>();
            if ((flags & JadeMotionFlags.HasWeaponTrack) != 0)
            {
                weaponTrack = new WeaponPose6DoF[frameCount];
                for (int i = 0; i < frameCount; ++i)
                {
                    Vec3 pos = ReadVec3(r);
                    Quat rot = ReadUnitQuat(r);
                    Vec3 scale = ReadVec3(r);
                    bool vis = r.ReadByte() != 0;
                    weaponTrack[i] = new WeaponPose6DoF(pos, rot, scale, vis);
                }
            }

            int eventCount = r.ReadInt32();
            if (eventCount < 0 || eventCount > MaxEvents)
                throw new InvalidDataException("Invalid .jmotion eventCount: " + eventCount);

            var events = new JadeMotionEvent[eventCount];
            for (int e = 0; e < eventCount; ++e)
            {
                int frame = r.ReadInt32();
                if (frame < 0 || frame >= frameCount)
                    throw new InvalidDataException("Out-of-range event frame: " + frame);
                var kind = (JadeMotionEventKind)r.ReadUInt16();
                int subId = r.ReadInt32();
                float val = r.ReadSingle();
                if (!float.IsFinite(val))
                    throw new InvalidDataException("Non-finite event value.");
                string tag = ReadUtf8(r, 256);
                events[e] = new JadeMotionEvent(frame, kind, subId, val, tag);
            }

            if (stream.CanSeek && stream.Position != stream.Length)
                throw new InvalidDataException("Trailing bytes in .jmotion stream.");

            return new JadeMotionClip
            {
                ClipId = clipId,
                FrameRate = frameRate,
                FrameCount = frameCount,
                BoneNames = bones,
                HipsLocalPosition = hips,
                BoneLocalRotations = rotations,
                RootPosition = rootPos,
                RootYawDeg = rootYaw,
                WeaponTrack = weaponTrack,
                Events = events,
            };
        }

        internal static void Validate(JadeMotionClip clip)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));
            if (string.IsNullOrWhiteSpace(clip.ClipId)) throw new InvalidDataException("ClipId required.");
            if (!float.IsFinite(clip.FrameRate) || clip.FrameRate <= 0f || clip.FrameRate > 240f)
                throw new InvalidDataException("Invalid FrameRate.");
            if (clip.FrameCount <= 0 || clip.FrameCount > MaxFrames)
                throw new InvalidDataException("Invalid FrameCount.");
            if (clip.BoneNames == null || clip.BoneNames.Length == 0 || clip.BoneNames.Length > MaxBones)
                throw new InvalidDataException("Invalid BoneNames.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int j = 0; j < clip.BoneNames.Length; ++j)
            {
                if (string.IsNullOrWhiteSpace(clip.BoneNames[j]) || !seen.Add(clip.BoneNames[j]))
                    throw new InvalidDataException("Duplicate or empty bone name.");
            }

            if (clip.HipsLocalPosition == null || clip.HipsLocalPosition.Length != clip.FrameCount)
                throw new InvalidDataException("HipsLocalPosition length mismatch.");
            for (int i = 0; i < clip.FrameCount; ++i)
                if (!clip.HipsLocalPosition[i].IsFinite) throw new InvalidDataException("Non-finite hips position.");

            if (clip.BoneLocalRotations == null || clip.BoneLocalRotations.Length != clip.FrameCount * clip.BoneNames.Length)
                throw new InvalidDataException("BoneLocalRotations length mismatch.");
            for (int i = 0; i < clip.BoneLocalRotations.Length; ++i)
                ValidateUnitQuat(clip.BoneLocalRotations[i]);

            bool hasRootPos = clip.RootPosition != null && clip.RootPosition.Length > 0;
            bool hasRootYaw = clip.RootYawDeg != null && clip.RootYawDeg.Length > 0;
            if (hasRootPos != hasRootYaw)
                throw new InvalidDataException("RootPosition and RootYawDeg must both be present or both empty.");
            if (hasRootPos)
            {
                if (clip.RootPosition!.Length != clip.FrameCount || clip.RootYawDeg!.Length != clip.FrameCount)
                    throw new InvalidDataException("Root motion length mismatch.");
                for (int i = 0; i < clip.FrameCount; ++i)
                {
                    if (!clip.RootPosition[i].IsFinite || !float.IsFinite(clip.RootYawDeg[i]))
                        throw new InvalidDataException("Non-finite root motion sample.");
                }
            }

            if (clip.WeaponTrack != null && clip.WeaponTrack.Length > 0)
            {
                if (clip.WeaponTrack.Length != clip.FrameCount)
                    throw new InvalidDataException("WeaponTrack length mismatch.");
                for (int i = 0; i < clip.FrameCount; ++i)
                {
                    var wp = clip.WeaponTrack[i];
                    if (!wp.LocalPosition.IsFinite || !wp.LocalScale.IsFinite)
                        throw new InvalidDataException("Non-finite weapon pose.");
                    ValidateUnitQuat(wp.LocalRotation);
                }
            }

            if (clip.Events != null)
            {
                if (clip.Events.Length > MaxEvents)
                    throw new InvalidDataException("Too many motion events.");
                for (int e = 0; e < clip.Events.Length; ++e)
                {
                    var ev = clip.Events[e] ?? throw new InvalidDataException("Null motion event.");
                    if (ev.Frame < 0 || ev.Frame >= clip.FrameCount)
                        throw new InvalidDataException("Event frame out of range.");
                    if (!float.IsFinite(ev.Value))
                        throw new InvalidDataException("Non-finite event value.");
                }
            }
        }

        private static void ValidateUnitQuat(Quat q)
        {
            if (!q.IsFinite || MathF.Abs(q.LengthSquared - 1f) > 0.01f)
                throw new InvalidDataException("Quaternion is not finite unit-length.");
        }

        private static void WriteUtf8(BinaryWriter w, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? "");
            if (bytes.Length > ushort.MaxValue) throw new InvalidDataException("String too long.");
            w.Write((ushort)bytes.Length);
            w.Write(bytes);
        }

        private static string ReadUtf8(BinaryReader r, int maxBytes)
        {
            ushort len = r.ReadUInt16();
            if (len > maxBytes) throw new InvalidDataException("String exceeds limit.");
            byte[] bytes = r.ReadBytes(len);
            if (bytes.Length != len) throw new EndOfStreamException("Truncated UTF-8 string.");
            return Encoding.UTF8.GetString(bytes);
        }

        private static void WriteVec3(BinaryWriter w, Vec3 v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        private static void WriteQuat(BinaryWriter w, Quat q) { w.Write(q.X); w.Write(q.Y); w.Write(q.Z); w.Write(q.W); }

        private static Vec3 ReadVec3(BinaryReader r)
        {
            var v = new Vec3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            if (!v.IsFinite) throw new InvalidDataException("Non-finite Vec3.");
            return v;
        }

        private static Quat ReadUnitQuat(BinaryReader r)
        {
            var q = new Quat(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            ValidateUnitQuat(q);
            return q.Normalized();
        }
    }

    // ---- manifest.json (Dual-Skin Asset Package Description) ----------------------------------

    internal sealed class JadeMaterialTextures
    {
        [JsonPropertyName("baseColor")]
        public string? BaseColor { get; set; }

        [JsonPropertyName("normal")]
        public string? Normal { get; set; }

        [JsonPropertyName("emissive")]
        public string? Emissive { get; set; }

        [JsonPropertyName("metallicRoughness")]
        public string? MetallicRoughness { get; set; }

        [JsonPropertyName("emissiveTintHex")]
        public string? EmissiveTintHex { get; set; }

        [JsonPropertyName("emissiveIntensity")]
        public float EmissiveIntensity { get; set; } = 1.0f;
    }

    internal sealed class JadeModelAssetRef
    {
        [JsonPropertyName("mesh")]
        public string MeshPath { get; set; } = "";

        [JsonPropertyName("scale")]
        public float Scale { get; set; } = 1.0f;

        [JsonPropertyName("materials")]
        public Dictionary<string, JadeMaterialTextures> Materials { get; set; } = new(StringComparer.Ordinal);
    }

    internal sealed class JadeSkinManifest
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("displayNameZh")]
        public string DisplayNameZh { get; set; } = "";

        [JsonPropertyName("displayNameEn")]
        public string DisplayNameEn { get; set; } = "";

        [JsonPropertyName("staff")]
        public JadeModelAssetRef Staff { get; set; } = new();

        [JsonPropertyName("glaive")]
        public JadeModelAssetRef Glaive { get; set; } = new();

        [JsonPropertyName("weaponIcon")]
        public string? WeaponIcon { get; set; }

        [JsonPropertyName("runeIcon")]
        public string? RuneIcon { get; set; }
    }

    internal sealed class JadeMotionManifestEntry
    {
        [JsonPropertyName("path")]
        public string Path { get; set; } = "";

        [JsonPropertyName("frameCount")]
        public int FrameCount { get; set; }

        [JsonPropertyName("frameRate")]
        public float FrameRate { get; set; } = 60f;
    }

    internal sealed class JadeAssetManifest
    {
        internal const int CurrentSchemaVersion = 1;

        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; set; } = CurrentSchemaVersion;

        [JsonPropertyName("defaultSkin")]
        public string DefaultSkin { get; set; } = "classic";

        [JsonPropertyName("skins")]
        public Dictionary<string, JadeSkinManifest> Skins { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("motions")]
        public Dictionary<string, JadeMotionManifestEntry> Motions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("vfxTextures")]
        public Dictionary<string, string> VfxTextures { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        [JsonPropertyName("audio")]
        public Dictionary<string, string> Audio { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        internal JadeSkinManifest? ResolveSkin(string? requestedSkinKey)
        {
            if (Skins == null || Skins.Count == 0) return null;
            if (!string.IsNullOrWhiteSpace(requestedSkinKey) && Skins.TryGetValue(requestedSkinKey.Trim(), out var exact))
                return exact;
            if (!string.IsNullOrWhiteSpace(DefaultSkin) && Skins.TryGetValue(DefaultSkin.Trim(), out var def))
                return def;
            foreach (var kv in Skins)
                return kv.Value;
            return null;
        }
    }

    internal static class JadeAssetManifestIO
    {
        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        internal static string Serialize(JadeAssetManifest manifest)
        {
            Validate(manifest);
            return JsonSerializer.Serialize(manifest, SerializerOptions);
        }

        internal static JadeAssetManifest Parse(string json)
        {
            var manifest = JsonSerializer.Deserialize<JadeAssetManifest>(json, SerializerOptions)
                ?? throw new InvalidDataException("Empty manifest.json.");
            Validate(manifest);
            return manifest;
        }

        internal static void SaveFile(string path, JadeAssetManifest manifest)
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(path, Serialize(manifest), Encoding.UTF8);
        }

        internal static JadeAssetManifest LoadFile(string path)
        {
            return Parse(File.ReadAllText(path, Encoding.UTF8));
        }

        internal static void Validate(JadeAssetManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (manifest.SchemaVersion != JadeAssetManifest.CurrentSchemaVersion)
                throw new InvalidDataException("Unsupported manifest schemaVersion: " + manifest.SchemaVersion);
            if (manifest.Skins == null || manifest.Skins.Count == 0)
                throw new InvalidDataException("Manifest must declare at least one skin.");
            foreach (var kv in manifest.Skins)
            {
                var skin = kv.Value ?? throw new InvalidDataException("Null skin entry: " + kv.Key);
                if (string.IsNullOrWhiteSpace(skin.Staff?.MeshPath))
                    throw new InvalidDataException("Skin missing staff mesh path: " + kv.Key);
                if (string.IsNullOrWhiteSpace(skin.Glaive?.MeshPath))
                    throw new InvalidDataException("Skin missing glaive mesh path: " + kv.Key);
                ValidateRelativePath(skin.Staff.MeshPath);
                ValidateRelativePath(skin.Glaive.MeshPath);
            }
            if (manifest.Motions != null)
            {
                foreach (var kv in manifest.Motions)
                {
                    var m = kv.Value ?? throw new InvalidDataException("Null motion entry: " + kv.Key);
                    ValidateRelativePath(m.Path);
                }
            }
        }

        internal static void ValidateRelativePath(string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath))
                throw new InvalidDataException("Asset relative path is empty.");
            if (Path.IsPathRooted(relativePath) || relativePath.Contains("..", StringComparison.Ordinal))
                throw new InvalidDataException("Asset path must be relative and stay inside package root: " + relativePath);
        }
    }

    internal static class JadeAssetPathResolver
    {
        internal const string ManifestFileName = "manifest.json";

        // A studio export can augment a legacy package without rewriting its manifest.
        internal static string? ResolveB1Motion(string assetDir, string? localAppDataDir, Func<string, bool>? fileExists = null)
        {
            Func<string, bool> exists = fileExists ?? File.Exists;
            string sibling = Path.Combine(assetDir, "motions", "jade_b1.jmotion");
            if (exists(sibling)) return sibling;
            if (string.IsNullOrWhiteSpace(localAppDataDir)) return null;
            string studio = Path.Combine(localAppDataDir, "NRFW", "CerimStudio", "exports", "JadeStaff", "jade_b1.jmotion");
            return exists(studio) ? studio : null;
        }

        // Resolution priority:
        // 1. Explicit AssetDir override (if non-empty and exists)
        // 2. <GameRoot>/UserData/JadeStaff (if exists)
        // 3. %LOCALAPPDATA%/NRFW/JadeStaffAssets (if exists)
        internal static string? ResolveAssetDirectory(
            string? configuredAssetDir,
            string? gameRootDir,
            string? localAppDataDir,
            Func<string, bool>? directoryExists = null)
        {
            Func<string, bool> exists = directoryExists ?? Directory.Exists;

            if (!string.IsNullOrWhiteSpace(configuredAssetDir))
            {
                string explicitDir = configuredAssetDir.Trim();
                if (exists(explicitDir))
                    return explicitDir;
            }

            if (!string.IsNullOrWhiteSpace(gameRootDir))
            {
                string gameUserData = Path.Combine(gameRootDir.Trim(), "UserData", "JadeStaff");
                if (exists(gameUserData))
                    return gameUserData;
            }

            if (!string.IsNullOrWhiteSpace(localAppDataDir))
            {
                string fallback = Path.Combine(localAppDataDir.Trim(), "NRFW", "JadeStaffAssets");
                if (exists(fallback))
                    return fallback;
            }

            return null;
        }
    }
}
