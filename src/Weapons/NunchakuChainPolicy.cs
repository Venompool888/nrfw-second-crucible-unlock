using System;
using System.Collections.Generic;

namespace NRFWWeapons
{
    internal readonly struct ChainVec2
    {
        internal readonly float X;
        internal readonly float Y;

        internal ChainVec2(float x, float y)
        {
            X = x;
            Y = y;
        }

        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y);
    }

    internal readonly struct ChainVec3
    {
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;

        internal static readonly ChainVec3 Zero = new(0f, 0f, 0f);
        internal static readonly ChainVec3 Up = new(0f, 1f, 0f);
        internal static readonly ChainVec3 Down = new(0f, -1f, 0f);
        internal static readonly ChainVec3 Forward = new(0f, 0f, 1f);
        internal static readonly ChainVec3 Right = new(1f, 0f, 0f);

        internal ChainVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);
        internal float LengthSquared => X * X + Y * Y + Z * Z;
        internal float Length => MathF.Sqrt(LengthSquared);

        internal ChainVec3 Normalized
        {
            get
            {
                float len = Length;
                return len > 1e-6f ? new ChainVec3(X / len, Y / len, Z / len) : Zero;
            }
        }

        public static ChainVec3 operator +(ChainVec3 a, ChainVec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static ChainVec3 operator -(ChainVec3 a, ChainVec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static ChainVec3 operator -(ChainVec3 a) => new(-a.X, -a.Y, -a.Z);
        public static ChainVec3 operator *(ChainVec3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
        public static ChainVec3 operator *(float s, ChainVec3 a) => new(a.X * s, a.Y * s, a.Z * s);
        public static ChainVec3 operator /(ChainVec3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);

        internal static float Dot(ChainVec3 a, ChainVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        internal static ChainVec3 Cross(ChainVec3 a, ChainVec3 b) =>
            new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        internal static float Distance(ChainVec3 a, ChainVec3 b) => (a - b).Length;

        internal static ChainVec3 Lerp(ChainVec3 a, ChainVec3 b, float t)
        {
            float c = Math.Clamp(t, 0f, 1f);
            return new ChainVec3(
                a.X + (b.X - a.X) * c,
                a.Y + (b.Y - a.Y) * c,
                a.Z + (b.Z - a.Z) * c);
        }
    }

    internal readonly struct ChainVec4
    {
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;
        internal readonly float W;

        internal ChainVec4(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }
    }

    internal readonly struct ChainColor32
    {
        internal static readonly ChainColor32 White = new(255, 255, 255, 255);

        internal readonly byte R;
        internal readonly byte G;
        internal readonly byte B;
        internal readonly byte A;

        internal ChainColor32(byte r, byte g, byte b, byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }
    }

    internal readonly struct ChainQuat
    {
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;
        internal readonly float W;

        internal static readonly ChainQuat Identity = new(0f, 0f, 0f, 1f);

        internal ChainQuat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z) && float.IsFinite(W);

        internal ChainQuat Normalized
        {
            get
            {
                float lenSq = X * X + Y * Y + Z * Z + W * W;
                if (lenSq <= 1e-12f || !float.IsFinite(lenSq)) return Identity;
                float inv = 1f / MathF.Sqrt(lenSq);
                return new ChainQuat(X * inv, Y * inv, Z * inv, W * inv);
            }
        }

        internal static ChainQuat Inverse(ChainQuat q)
        {
            float lenSq = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
            if (lenSq <= 1e-12f || !float.IsFinite(lenSq)) return Identity;
            float inv = 1f / lenSq;
            return new ChainQuat(-q.X * inv, -q.Y * inv, -q.Z * inv, q.W * inv);
        }

        internal static ChainQuat Multiply(ChainQuat a, ChainQuat b) =>
            new(
                a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public static ChainQuat operator *(ChainQuat a, ChainQuat b) => Multiply(a, b);

        internal ChainVec3 Rotate(ChainVec3 v)
        {
            float tx = 2f * (Y * v.Z - Z * v.Y);
            float ty = 2f * (Z * v.X - X * v.Z);
            float tz = 2f * (X * v.Y - Y * v.X);
            return new ChainVec3(
                v.X + W * tx + (Y * tz - Z * ty),
                v.Y + W * ty + (Z * tx - X * tz),
                v.Z + W * tz + (X * ty - Y * tx));
        }

        internal static ChainQuat FromAxisAngle(ChainVec3 axis, float radians)
        {
            ChainVec3 n = axis.Normalized;
            if (n.LengthSquared <= 1e-12f) return Identity;
            float half = radians * 0.5f;
            float s = MathF.Sin(half);
            return new ChainQuat(n.X * s, n.Y * s, n.Z * s, MathF.Cos(half)).Normalized;
        }

        internal static ChainQuat FromToRotation(ChainVec3 fromDir, ChainVec3 toDir)
        {
            ChainVec3 f = fromDir.Normalized;
            ChainVec3 t = toDir.Normalized;
            if (f.LengthSquared <= 1e-12f || t.LengthSquared <= 1e-12f) return Identity;

            float dot = Math.Clamp(ChainVec3.Dot(f, t), -1f, 1f);
            if (dot > 0.9999999f) return Identity;

            if (dot < -0.999999f)
            {
                ChainVec3 ortho = ChainVec3.Cross(ChainVec3.Right, f);
                if (ortho.LengthSquared < 1e-6f)
                    ortho = ChainVec3.Cross(ChainVec3.Forward, f);
                ortho = ortho.Normalized;
                return new ChainQuat(ortho.X, ortho.Y, ortho.Z, 0f);
            }

            ChainVec3 c = ChainVec3.Cross(f, t);
            return new ChainQuat(c.X, c.Y, c.Z, 1f + dot).Normalized;
        }
    }

    internal static class NunchakuChainPolicy
    {
        // Verified offline from public 22928553 ironwhipChainsView.prefab (nunchuckA_MDL, 2648 verts, 3908 tris, 9 links).
        internal const float ChainRangeY = 0.26f;
        internal const float MinLinkSpanY = 0.05f;

        internal const float GripAnchorY = -0.245f;
        internal const float FarHandleAnchorY = 0.245f;
        internal const float MinFarHandleLength = 0.15f;

        internal const float MaxLinkBendDeg = 32.0f;
        internal const float MaxClevisBendDeg = 38.0f;
        internal const float GravityY = -9.81f;
        internal const float Damping = 0.965f;
        internal const float SheathDamping = 0.70f;
        internal const int ConstraintIterations = 8;
        internal const float MinStepDt = 1e-4f;
        internal const float MaxStepDt = 0.05f;
        internal const float HitchClampMaxDt = 0.5f;
        internal const float TeleportThreshold = 2.0f;
        internal const float TwistFollowBlend = 0.15f;
        internal const float MaxTwistFollowDegPerStep = 8.0f;

        internal const float GripCapsuleStartY = -0.72f;
        internal const float GripCapsuleEndY = -0.26f;
        internal const float GripCapsuleRadius = 0.065f;

        internal const float IdleFoldBias = 1.6f;
        internal const float IdleSpeedThreshold = 0.5f;
        internal const int MaxSoftChainFaults = 3;

        internal static float ComputeUniformChainScale(float scaleX, float scaleY, float scaleZ)
        {
            if (float.IsFinite(scaleY) && MathF.Abs(scaleY) > 1e-4f)
                return MathF.Abs(scaleY);
            float maxAbs = MathF.Max(
                float.IsFinite(scaleX) ? MathF.Abs(scaleX) : 0f,
                float.IsFinite(scaleZ) ? MathF.Abs(scaleZ) : 0f);
            return maxAbs > 1e-4f ? maxAbs : 1f;
        }

        internal static ChainVec3 ComputeCompensatingLocalScale(float worldScale, float scaleX, float scaleY, float scaleZ)
        {
            float safeWorld = float.IsFinite(worldScale) && worldScale > 1e-4f ? worldScale : 1f;
            float Comp(float axis) => float.IsFinite(axis) && MathF.Abs(axis) > 1e-4f ? safeWorld / axis : 1f;
            return new ChainVec3(Comp(scaleX), Comp(scaleY), Comp(scaleZ));
        }
    }

    internal sealed class NunchakuPartMeshData
    {
        internal ChainVec3[] Vertices { get; init; } = Array.Empty<ChainVec3>();
        internal ChainVec3[] Normals { get; init; } = Array.Empty<ChainVec3>();
        internal ChainVec4[] Tangents { get; init; } = Array.Empty<ChainVec4>();
        internal ChainVec2[] UVs { get; init; } = Array.Empty<ChainVec2>();
        internal ChainColor32[] Colors { get; init; } = Array.Empty<ChainColor32>();
        internal int[] Triangles { get; init; } = Array.Empty<int>();
        internal float PivotOffsetY { get; init; }
        internal float RestCenterY { get; init; }
    }

    internal sealed class NunchakuSplitResult
    {
        internal bool Success { get; init; }
        internal string Reason { get; init; } = "";
        internal NunchakuPartMeshData GripPart { get; init; }
        internal NunchakuPartMeshData[] LinkParts { get; init; } = Array.Empty<NunchakuPartMeshData>();
        internal NunchakuPartMeshData FarHandlePart { get; init; }
        internal float[] JointRestY { get; init; } = Array.Empty<float>();
        internal float[] SegmentLengths { get; init; } = Array.Empty<float>();
        internal float[] LinkLerpT { get; init; } = Array.Empty<float>();
        internal int TotalInputTriangles { get; init; }
        internal int TotalOutputTriangles { get; init; }
    }

    internal static class NunchakuMeshSplitter
    {
        private sealed class ComponentBucket
        {
            internal readonly List<int> Vertices = new();
            internal readonly List<int> Triangles = new();
            internal float MinY = float.PositiveInfinity;
            internal float MaxY = float.NegativeInfinity;
            internal double SumY;

            internal float MeanY => Vertices.Count > 0 ? (float)(SumY / Vertices.Count) : 0f;
            internal float SpanY => Vertices.Count > 0 ? MaxY - MinY : 0f;
            internal float MaxAbsY => Vertices.Count > 0 ? MathF.Max(MathF.Abs(MinY), MathF.Abs(MaxY)) : 0f;
        }

        internal static NunchakuSplitResult Split(
            ChainVec3[] vertices,
            ChainVec3[] normals,
            ChainVec4[] tangents,
            ChainVec2[] uvs,
            int[] triangles,
            ChainColor32[] colors = null)
        {
            if (vertices == null || vertices.Length == 0 || triangles == null || triangles.Length < 3)
                return Fail("empty mesh");

            int vCount = vertices.Length;
            int[] parent = new int[vCount];
            for (int i = 0; i < vCount; ++i) parent[i] = i;

            int Find(int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }
                return x;
            }

            void Union(int a, int b)
            {
                int ra = Find(a);
                int rb = Find(b);
                if (ra != rb) parent[rb] = ra;
            }

            var validTriangles = new List<int>(triangles.Length);
            for (int i = 0; i + 2 < triangles.Length; i += 3)
            {
                int a = triangles[i];
                int b = triangles[i + 1];
                int c = triangles[i + 2];
                if ((uint)a >= (uint)vCount || (uint)b >= (uint)vCount || (uint)c >= (uint)vCount)
                    continue;
                Union(a, b);
                Union(a, c);
                validTriangles.Add(a);
                validTriangles.Add(b);
                validTriangles.Add(c);
            }

            int validTriCount = validTriangles.Count / 3;
            if (validTriCount == 0)
                return Fail("no valid triangles");

            var buckets = new Dictionary<int, ComponentBucket>();
            for (int v = 0; v < vCount; ++v)
            {
                int root = Find(v);
                if (!buckets.TryGetValue(root, out var bucket))
                {
                    bucket = new ComponentBucket();
                    buckets[root] = bucket;
                }
                float y = vertices[v].Y;
                bucket.Vertices.Add(v);
                if (y < bucket.MinY) bucket.MinY = y;
                if (y > bucket.MaxY) bucket.MaxY = y;
                bucket.SumY += y;
            }

            for (int i = 0; i < validTriangles.Count; i += 3)
            {
                int root = Find(validTriangles[i]);
                var bucket = buckets[root];
                bucket.Triangles.Add(validTriangles[i]);
                bucket.Triangles.Add(validTriangles[i + 1]);
                bucket.Triangles.Add(validTriangles[i + 2]);
            }

            var linkBuckets = new List<ComponentBucket>();
            var gripBuckets = new List<ComponentBucket>();
            var farBuckets = new List<ComponentBucket>();

            foreach (var bucket in buckets.Values)
            {
                if (bucket.Triangles.Count == 0) continue;

                if (bucket.MaxAbsY <= NunchakuChainPolicy.ChainRangeY && bucket.SpanY > NunchakuChainPolicy.MinLinkSpanY)
                {
                    linkBuckets.Add(bucket);
                }
                else if (bucket.MeanY < 0f)
                {
                    gripBuckets.Add(bucket);
                }
                else
                {
                    farBuckets.Add(bucket);
                }
            }

            if (linkBuckets.Count == 0)
                return Fail("no chain link components found", validTriCount);
            if (gripBuckets.Count == 0)
                return Fail("no gripped handle components found", validTriCount);
            if (farBuckets.Count == 0)
                return Fail("no far handle components found", validTriCount);

            linkBuckets.Sort((a, b) => a.MeanY.CompareTo(b.MeanY));

            bool hasNormals = normals != null && normals.Length == vCount;
            bool hasTangents = tangents != null && tangents.Length == vCount;
            bool hasUvs = uvs != null && uvs.Length == vCount;
            bool hasColors = colors != null && colors.Length == vCount;

            NunchakuPartMeshData BuildPart(IReadOnlyList<ComponentBucket> parts, float pivotOffsetY, float restCenterY)
            {
                var remap = new Dictionary<int, int>();
                var outVerts = new List<ChainVec3>();
                var outNormals = hasNormals ? new List<ChainVec3>() : null;
                var outTangents = hasTangents ? new List<ChainVec4>() : null;
                var outUvs = hasUvs ? new List<ChainVec2>() : null;
                var outColors = new List<ChainColor32>();
                var outTris = new List<int>();

                foreach (var bucket in parts)
                {
                    foreach (int idx in bucket.Triangles)
                    {
                        if (!remap.TryGetValue(idx, out int mapped))
                        {
                            mapped = outVerts.Count;
                            remap[idx] = mapped;
                            ChainVec3 v = vertices[idx];
                            outVerts.Add(new ChainVec3(v.X, v.Y - pivotOffsetY, v.Z));
                            if (outNormals != null) outNormals.Add(normals[idx]);
                            if (outTangents != null) outTangents.Add(tangents[idx]);
                            if (outUvs != null) outUvs.Add(uvs[idx]);
                            outColors.Add(hasColors ? colors[idx] : ChainColor32.White);
                        }
                        outTris.Add(mapped);
                    }
                }

                return new NunchakuPartMeshData
                {
                    Vertices = outVerts.ToArray(),
                    Normals = outNormals?.ToArray() ?? Array.Empty<ChainVec3>(),
                    Tangents = outTangents?.ToArray() ?? Array.Empty<ChainVec4>(),
                    UVs = outUvs?.ToArray() ?? Array.Empty<ChainVec2>(),
                    Colors = outColors.ToArray(),
                    Triangles = outTris.ToArray(),
                    PivotOffsetY = pivotOffsetY,
                    RestCenterY = restCenterY,
                };
            }

            var gripPart = BuildPart(gripBuckets, 0f, 0f);
            var linkParts = new NunchakuPartMeshData[linkBuckets.Count];
            for (int i = 0; i < linkBuckets.Count; ++i)
            {
                float centerY = linkBuckets[i].MeanY;
                linkParts[i] = BuildPart(new[] { linkBuckets[i] }, centerY, centerY);
            }
            var farPart = BuildPart(farBuckets, NunchakuChainPolicy.FarHandleAnchorY, NunchakuChainPolicy.FarHandleAnchorY);

            float farMaxY = NunchakuChainPolicy.FarHandleAnchorY + NunchakuChainPolicy.MinFarHandleLength;
            foreach (var fb in farBuckets)
            {
                if (fb.MaxY > farMaxY) farMaxY = fb.MaxY;
            }

            int linkCount = linkParts.Length;
            var jointRestY = new float[linkCount + 2];
            jointRestY[0] = NunchakuChainPolicy.GripAnchorY;
            for (int k = 1; k < linkCount; ++k)
                jointRestY[k] = 0.5f * (linkParts[k - 1].RestCenterY + linkParts[k].RestCenterY);
            jointRestY[linkCount] = NunchakuChainPolicy.FarHandleAnchorY;
            jointRestY[linkCount + 1] = farMaxY;

            var segLengths = new float[linkCount + 1];
            for (int i = 0; i < segLengths.Length; ++i)
                segLengths[i] = MathF.Max(jointRestY[i + 1] - jointRestY[i], 0.01f);

            var linkLerpT = new float[linkCount];
            for (int i = 0; i < linkCount; ++i)
                linkLerpT[i] = Math.Clamp((linkParts[i].RestCenterY - jointRestY[i]) / segLengths[i], 0f, 1f);

            int outputTris = gripPart.Triangles.Length / 3 + farPart.Triangles.Length / 3;
            for (int i = 0; i < linkCount; ++i)
                outputTris += linkParts[i].Triangles.Length / 3;

            return new NunchakuSplitResult
            {
                Success = true,
                Reason = "ok",
                GripPart = gripPart,
                LinkParts = linkParts,
                FarHandlePart = farPart,
                JointRestY = jointRestY,
                SegmentLengths = segLengths,
                LinkLerpT = linkLerpT,
                TotalInputTriangles = validTriCount,
                TotalOutputTriangles = outputTris,
            };
        }

        private static NunchakuSplitResult Fail(string reason, int inputTris = 0) =>
            new()
            {
                Success = false,
                Reason = reason,
                TotalInputTriangles = inputTris,
            };
    }

    internal sealed class NunchakuChainSolver
    {
        private readonly int _linkCount;
        private readonly float[] _segmentLengths;
        private readonly float[] _linkLerpT;
        private readonly float[] _invMass;
        private readonly ChainVec3[] _prevSegDir;
        private readonly ChainQuat[] _prevSegRot;
        private ChainVec3 _lastRigPos;
        private ChainQuat _lastRigRot = ChainQuat.Identity;
        private float _scale = 1f;

        internal ChainVec3[] NodePos { get; }
        internal ChainVec3[] NodePrevPos { get; }
        internal ChainVec3[] LinkWorldPos { get; }
        internal ChainQuat[] LinkWorldRot { get; }
        internal ChainVec3 FarHandleWorldPos { get; private set; }
        internal ChainQuat FarHandleWorldRot { get; private set; } = ChainQuat.Identity;
        internal ChainVec3 FarHandleTipWorldPos { get; private set; }
        internal bool Initialized { get; private set; }

        internal NunchakuChainSolver(NunchakuSplitResult split)
        {
            if (split == null || !split.Success || split.LinkParts.Length == 0 ||
                split.SegmentLengths.Length != split.LinkParts.Length + 1 ||
                split.LinkLerpT.Length != split.LinkParts.Length)
                throw new ArgumentException("Invalid NunchakuSplitResult", nameof(split));

            _linkCount = split.LinkParts.Length;
            _segmentLengths = (float[])split.SegmentLengths.Clone();
            _linkLerpT = (float[])split.LinkLerpT.Clone();

            int nodeCount = _linkCount + 2;
            NodePos = new ChainVec3[nodeCount];
            NodePrevPos = new ChainVec3[nodeCount];
            LinkWorldPos = new ChainVec3[_linkCount];
            LinkWorldRot = new ChainQuat[_linkCount];
            _prevSegDir = new ChainVec3[_linkCount + 1];
            _prevSegRot = new ChainQuat[_linkCount + 1];

            _invMass = new float[nodeCount];
            _invMass[0] = 0f;
            for (int i = 1; i < _linkCount; ++i)
                _invMass[i] = 1.0f;
            _invMass[_linkCount] = 0.6f;
            _invMass[_linkCount + 1] = 0.35f;
        }

        internal void Reset(ChainVec3 rigWorldPos, ChainQuat rigWorldRot, float scale = 1f)
        {
            if (!rigWorldPos.IsFinite || !rigWorldRot.IsFinite) return;

            _scale = float.IsFinite(scale) && scale > 1e-4f ? scale : 1f;
            ChainQuat rot = rigWorldRot.Normalized;
            ChainVec3 anchor0 = rigWorldPos + rot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripAnchorY * _scale, 0f));
            ChainVec3 gripUp = rot.Rotate(ChainVec3.Up).Normalized;
            ChainVec3 foldDir = rot.Rotate(ChainVec3.Forward).Normalized;
            ChainVec3 targetDown = (ChainVec3.Down + foldDir * 0.35f).Normalized;

            NodePos[0] = anchor0;
            NodePrevPos[0] = anchor0;

            ChainVec3 prevDir = gripUp;
            for (int i = 0; i < _segmentLengths.Length; ++i)
            {
                float maxDeg = (i == 0 || i == _linkCount)
                    ? NunchakuChainPolicy.MaxClevisBendDeg
                    : NunchakuChainPolicy.MaxLinkBendDeg;
                ChainVec3 desiredDir = ChainVec3.Lerp(prevDir, targetDown, 0.75f).Normalized;
                if (desiredDir.LengthSquared <= 1e-12f) desiredDir = prevDir;
                ChainVec3 clampedDir = ClampDirection(prevDir, desiredDir, maxDeg);
                NodePos[i + 1] = NodePos[i] + clampedDir * (_segmentLengths[i] * _scale);
                NodePrevPos[i + 1] = NodePos[i + 1];
                prevDir = clampedDir;
            }

            ProjectFinalPoseWithCapsule(rigWorldPos, rot, anchor0, gripUp);

            for (int i = 0; i < NodePos.Length; ++i)
                NodePrevPos[i] = NodePos[i];

            _lastRigPos = rigWorldPos;
            _lastRigRot = rot;
            Initialized = true;
            ComputeOutputs(rot, gripUp, initializeTwist: true, applyTwistSpring: false);
        }

        internal void Step(ChainVec3 rigWorldPos, ChainQuat rigWorldRot, float dt, float scale = 1f, bool sheathed = false)
        {
            if (!rigWorldPos.IsFinite || !rigWorldRot.IsFinite)
                return;

            float safeScale = float.IsFinite(scale) && scale > 1e-4f ? scale : _scale;
            ChainQuat rot = rigWorldRot.Normalized;
            if (!Initialized)
            {
                Reset(rigWorldPos, rot, safeScale);
                return;
            }

            if (MathF.Abs(safeScale - _scale) > 1e-4f)
            {
                float ratio = safeScale / _scale;
                for (int i = 0; i < NodePos.Length; ++i)
                {
                    NodePos[i] = rigWorldPos + (NodePos[i] - rigWorldPos) * ratio;
                    NodePrevPos[i] = rigWorldPos + (NodePrevPos[i] - rigWorldPos) * ratio;
                }
                _scale = safeScale;
            }

            ChainVec3 anchor0 = rigWorldPos + rot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripAnchorY * _scale, 0f));
            ChainVec3 gripUp = rot.Rotate(ChainVec3.Up).Normalized;

            if (ChainVec3.Distance(anchor0, NodePos[0]) > NunchakuChainPolicy.TeleportThreshold * MathF.Max(1f, _scale))
            {
                Reset(rigWorldPos, rot, _scale);
                return;
            }

            bool skipIntegration = !float.IsFinite(dt) || dt <= NunchakuChainPolicy.MinStepDt || dt > NunchakuChainPolicy.HitchClampMaxDt;
            if (skipIntegration)
            {
                for (int iter = 0; iter < 4; ++iter)
                {
                    NodePos[0] = anchor0;
                    SolveDistanceConstraints();
                    ApplyAngleClamps(gripUp);
                    ApplyGripCapsulePushOut(rigWorldPos, rot);
                }

                ProjectFinalPoseWithCapsule(rigWorldPos, rot, anchor0, gripUp);
                for (int i = 0; i < NodePos.Length; ++i)
                {
                    if (!NodePos[i].IsFinite)
                    {
                        Reset(rigWorldPos, rot, _scale);
                        return;
                    }
                    NodePrevPos[i] = NodePos[i];
                }

                _lastRigPos = rigWorldPos;
                _lastRigRot = rot;
                ComputeOutputs(rot, gripUp, initializeTwist: false, applyTwistSpring: false);
                return;
            }

            float stepDt = MathF.Min(dt, NunchakuChainPolicy.MaxStepDt);
            if (sheathed)
            {
                // Carry chain with sheath socket so sprinting/dodging injects zero world-velocity whip, then settle calmly under gravity.
                ChainQuat deltaRigRot = ChainQuat.Multiply(rot, ChainQuat.Inverse(_lastRigRot)).Normalized;
                for (int i = 1; i < NodePos.Length; ++i)
                {
                    NodePos[i] = rigWorldPos + deltaRigRot.Rotate(NodePos[i] - _lastRigPos);
                    NodePrevPos[i] = rigWorldPos + deltaRigRot.Rotate(NodePrevPos[i] - _lastRigPos);
                }

                ChainVec3 sheathFold = rot.Rotate(ChainVec3.Forward).Normalized * (NunchakuChainPolicy.IdleFoldBias * 0.5f);
                ChainVec3 sheathAccel = new ChainVec3(0f, NunchakuChainPolicy.GravityY, 0f) + sheathFold;
                float sheathDtSq = stepDt * stepDt;
                for (int i = 1; i < NodePos.Length; ++i)
                {
                    ChainVec3 current = NodePos[i];
                    ChainVec3 vel = (current - NodePrevPos[i]) * NunchakuChainPolicy.SheathDamping;
                    NodePrevPos[i] = current;
                    NodePos[i] = current + vel + sheathAccel * sheathDtSq;
                }
            }
            else
            {
                float anchorSpeed = ChainVec3.Distance(anchor0, NodePrevPos[0]) / stepDt;
                ChainVec3 foldBias = ChainVec3.Zero;
                if (anchorSpeed < NunchakuChainPolicy.IdleSpeedThreshold)
                {
                    float biasWeight = NunchakuChainPolicy.IdleFoldBias *
                                       (1f - anchorSpeed / NunchakuChainPolicy.IdleSpeedThreshold);
                    foldBias = rot.Rotate(ChainVec3.Forward).Normalized * biasWeight;
                }

                ChainVec3 accel = new ChainVec3(0f, NunchakuChainPolicy.GravityY, 0f) + foldBias;
                float dtSq = stepDt * stepDt;

                for (int i = 1; i < NodePos.Length; ++i)
                {
                    ChainVec3 current = NodePos[i];
                    ChainVec3 vel = (current - NodePrevPos[i]) * NunchakuChainPolicy.Damping;
                    NodePrevPos[i] = current;
                    NodePos[i] = current + vel + accel * dtSq;
                }
            }

            NodePrevPos[0] = NodePos[0];
            NodePos[0] = anchor0;

            for (int iter = 0; iter < NunchakuChainPolicy.ConstraintIterations; ++iter)
            {
                NodePos[0] = anchor0;
                SolveDistanceConstraints();
                ApplyAngleClamps(gripUp);
                ApplyGripCapsulePushOut(rigWorldPos, rot);
            }

            ProjectFinalPoseWithCapsule(rigWorldPos, rot, anchor0, gripUp);

            for (int i = 0; i < NodePos.Length; ++i)
            {
                if (!NodePos[i].IsFinite)
                {
                    Reset(rigWorldPos, rot, _scale);
                    return;
                }
            }

            _lastRigPos = rigWorldPos;
            _lastRigRot = rot;
            ComputeOutputs(rot, gripUp, initializeTwist: false, applyTwistSpring: true);
        }

        private void SolveDistanceConstraints()
        {
            for (int i = 0; i < _segmentLengths.Length; ++i)
            {
                ChainVec3 a = NodePos[i];
                ChainVec3 b = NodePos[i + 1];
                ChainVec3 delta = b - a;
                float dist = delta.Length;
                float target = _segmentLengths[i] * _scale;
                if (dist <= 1e-6f) continue;

                float wA = _invMass[i];
                float wB = _invMass[i + 1];
                float wSum = wA + wB;
                if (wSum <= 1e-6f) continue;

                float corr = (dist - target) / dist;
                ChainVec3 offset = delta * corr;
                if (wA > 0f) NodePos[i] = a + offset * (wA / wSum);
                if (wB > 0f) NodePos[i + 1] = b - offset * (wB / wSum);
            }
        }

        private void ApplyAngleClamps(ChainVec3 gripUp)
        {
            for (int i = 0; i < _segmentLengths.Length; ++i)
            {
                ChainVec3 prevDir = i == 0 ? gripUp : (NodePos[i] - NodePos[i - 1]).Normalized;
                if (prevDir.LengthSquared <= 1e-12f) prevDir = gripUp;

                ChainVec3 seg = NodePos[i + 1] - NodePos[i];
                float segLen = seg.Length;
                ChainVec3 dir = segLen > 1e-6f ? seg / segLen : prevDir;

                float maxDeg = (i == 0 || i == _linkCount)
                    ? NunchakuChainPolicy.MaxClevisBendDeg
                    : NunchakuChainPolicy.MaxLinkBendDeg;
                ChainVec3 clamped = ClampDirection(prevDir, dir, maxDeg);
                NodePos[i + 1] = NodePos[i] + clamped * (segLen > 1e-6f ? segLen : _segmentLengths[i] * _scale);
            }
        }

        private void EnforceFinalPoseConstraints(ChainVec3 anchor0, ChainVec3 gripUp)
        {
            NodePos[0] = anchor0;
            for (int i = 0; i < _segmentLengths.Length; ++i)
            {
                ChainVec3 prevDir = i == 0 ? gripUp : (NodePos[i] - NodePos[i - 1]).Normalized;
                if (prevDir.LengthSquared <= 1e-12f) prevDir = gripUp;

                ChainVec3 seg = NodePos[i + 1] - NodePos[i];
                ChainVec3 dir = seg.Length > 1e-6f ? seg.Normalized : prevDir;
                float maxDeg = (i == 0 || i == _linkCount)
                    ? NunchakuChainPolicy.MaxClevisBendDeg
                    : NunchakuChainPolicy.MaxLinkBendDeg;
                ChainVec3 clamped = ClampDirection(prevDir, dir, maxDeg);
                NodePos[i + 1] = NodePos[i] + clamped * (_segmentLengths[i] * _scale);
            }
        }

        private void ProjectFinalPoseWithCapsule(ChainVec3 rigWorldPos, ChainQuat rigWorldRot, ChainVec3 anchor0, ChainVec3 gripUp)
        {
            for (int pass = 0; pass < 3; ++pass)
            {
                EnforceFinalPoseConstraints(anchor0, gripUp);
                if (!ApplyGripCapsulePushOut(rigWorldPos, rigWorldRot))
                    return;
                if (pass < 2)
                {
                    NodePos[0] = anchor0;
                    SolveDistanceConstraints();
                }
            }

            // Final exact-length sweep that preserves grip capsule clearance for nodes >= 2 and the entire far-handle segment.
            ChainVec3 capA = rigWorldPos + rigWorldRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleStartY * _scale, 0f));
            ChainVec3 capB = rigWorldPos + rigWorldRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleEndY * _scale, 0f));
            ChainVec3 ab = capB - capA;
            float abLenSq = ab.LengthSquared;
            float radius = NunchakuChainPolicy.GripCapsuleRadius * _scale;
            ChainVec3 fallbackPush = rigWorldRot.Rotate(ChainVec3.Forward).Normalized;

            NodePos[0] = anchor0;
            for (int i = 0; i < _segmentLengths.Length; ++i)
            {
                float segLen = _segmentLengths[i] * _scale;
                ChainVec3 prevDir = i == 0 ? gripUp : (NodePos[i] - NodePos[i - 1]).Normalized;
                if (prevDir.LengthSquared <= 1e-12f) prevDir = gripUp;

                ChainVec3 seg = NodePos[i + 1] - NodePos[i];
                ChainVec3 dir = seg.Length > 1e-6f ? seg.Normalized : prevDir;
                float maxDeg = (i == 0 || i == _linkCount)
                    ? NunchakuChainPolicy.MaxClevisBendDeg
                    : NunchakuChainPolicy.MaxLinkBendDeg;
                ChainVec3 clamped = ClampDirection(prevDir, dir, maxDeg);
                ChainVec3 cand = NodePos[i] + clamped * segLen;

                if (i >= 1 && abLenSq > 1e-8f)
                {
                    for (int sub = 0; sub < 3; ++sub)
                    {
                        float t = Math.Clamp(ChainVec3.Dot(cand - capA, ab) / abLenSq, 0f, 1f);
                        ChainVec3 closest = capA + ab * t;
                        ChainVec3 diff = cand - closest;
                        float dist = diff.Length;
                        if (dist >= radius) break;

                        ChainVec3 pushDir = dist > 1e-6f ? diff / dist : fallbackPush;
                        ChainVec3 pushed = closest + pushDir * (radius + 1e-4f * _scale);
                        ChainVec3 pushedDir = (pushed - NodePos[i]).Normalized;
                        if (pushedDir.LengthSquared <= 1e-12f) pushedDir = pushDir;
                        cand = NodePos[i] + pushedDir * segLen;
                    }
                }

                if (i == _linkCount && abLenSq > 1e-8f)
                {
                    for (int sub = 0; sub < 4; ++sub)
                    {
                        ClosestPointsSegments(NodePos[i], cand, capA, capB, out float s, out _, out ChainVec3 c1, out ChainVec3 c2);
                        ChainVec3 diff = c1 - c2;
                        float dist = diff.Length;
                        if (dist >= radius) break;

                        ChainVec3 pushDir = dist > 1e-6f
                            ? diff / dist
                            : ChainVec3.Cross(ab, cand - NodePos[i]).Normalized;
                        if (pushDir.LengthSquared <= 1e-12f) pushDir = fallbackPush;

                        float need = radius - dist + 2e-4f * _scale;
                        ChainVec3 pushedTip = cand + pushDir * (need / MathF.Max(s, 0.25f));
                        ChainVec3 pushedDir = (pushedTip - NodePos[i]).Normalized;
                        if (pushedDir.LengthSquared <= 1e-12f) pushedDir = pushDir;
                        cand = NodePos[i] + pushedDir * segLen;
                    }
                }

                NodePos[i + 1] = cand;
            }
        }

        private bool ApplyGripCapsulePushOut(ChainVec3 rigWorldPos, ChainQuat rigWorldRot)
        {
            ChainVec3 capA = rigWorldPos + rigWorldRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleStartY * _scale, 0f));
            ChainVec3 capB = rigWorldPos + rigWorldRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleEndY * _scale, 0f));
            ChainVec3 ab = capB - capA;
            float abLenSq = ab.LengthSquared;
            if (abLenSq <= 1e-8f) return false;

            float radius = NunchakuChainPolicy.GripCapsuleRadius * _scale;
            float margin = 1e-4f * _scale;
            ChainVec3 fallbackPush = rigWorldRot.Rotate(ChainVec3.Forward).Normalized;
            bool pushed = false;

            for (int i = 2; i < NodePos.Length; ++i)
            {
                ChainVec3 p = NodePos[i];
                float t = Math.Clamp(ChainVec3.Dot(p - capA, ab) / abLenSq, 0f, 1f);
                ChainVec3 closest = capA + ab * t;
                ChainVec3 diff = p - closest;
                float dist = diff.Length;
                if (dist < radius)
                {
                    ChainVec3 pushDir = dist > 1e-6f ? diff / dist : fallbackPush;
                    NodePos[i] = closest + pushDir * (radius + margin);
                    pushed = true;
                }
            }

            // Push the entire far-handle rigid segment (NodePos[_linkCount]..NodePos[_linkCount + 1]) out of the grip capsule.
            for (int pass = 0; pass < 2; ++pass)
            {
                ChainVec3 p0 = NodePos[_linkCount];
                ChainVec3 p1 = NodePos[_linkCount + 1];
                ClosestPointsSegments(p0, p1, capA, capB, out _, out _, out ChainVec3 c1, out ChainVec3 c2);
                ChainVec3 diff = c1 - c2;
                float dist = diff.Length;
                if (dist >= radius) break;

                ChainVec3 pushDir = dist > 1e-6f
                    ? diff / dist
                    : ChainVec3.Cross(ab, p1 - p0).Normalized;
                if (pushDir.LengthSquared <= 1e-12f) pushDir = fallbackPush;

                ChainVec3 push = pushDir * (radius - dist + margin);
                NodePos[_linkCount] = p0 + push;
                NodePos[_linkCount + 1] = p1 + push;
                pushed = true;
            }

            return pushed;
        }

        internal static void ClosestPointsSegments(
            ChainVec3 p1, ChainVec3 q1, ChainVec3 p2, ChainVec3 q2,
            out float s, out float t, out ChainVec3 c1, out ChainVec3 c2)
        {
            ChainVec3 d1 = q1 - p1;
            ChainVec3 d2 = q2 - p2;
            ChainVec3 r = p1 - p2;
            float a = d1.LengthSquared;
            float e = d2.LengthSquared;
            float f = ChainVec3.Dot(d2, r);

            if (a <= 1e-12f && e <= 1e-12f)
            {
                s = 0f;
                t = 0f;
                c1 = p1;
                c2 = p2;
                return;
            }

            if (a <= 1e-12f)
            {
                s = 0f;
                t = Math.Clamp(f / e, 0f, 1f);
            }
            else
            {
                float c = ChainVec3.Dot(d1, r);
                if (e <= 1e-12f)
                {
                    t = 0f;
                    s = Math.Clamp(-c / a, 0f, 1f);
                }
                else
                {
                    float b = ChainVec3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > 1e-12f ? Math.Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Math.Clamp(-c / a, 0f, 1f);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Math.Clamp((b - c) / a, 0f, 1f);
                    }
                }
            }

            c1 = p1 + d1 * s;
            c2 = p2 + d2 * t;
        }

        private static ChainVec3 ClampDirection(ChainVec3 prevDir, ChainVec3 dir, float maxDeg)
        {
            float dot = Math.Clamp(ChainVec3.Dot(prevDir, dir), -1f, 1f);
            float maxRad = maxDeg * (MathF.PI / 180f);
            float minDot = MathF.Cos(maxRad);
            if (dot >= minDot) return dir;

            ChainVec3 axis = ChainVec3.Cross(prevDir, dir);
            if (axis.LengthSquared <= 1e-10f)
            {
                axis = ChainVec3.Cross(prevDir, ChainVec3.Right);
                if (axis.LengthSquared <= 1e-10f)
                    axis = ChainVec3.Cross(prevDir, ChainVec3.Forward);
            }
            ChainQuat q = ChainQuat.FromAxisAngle(axis, maxRad);
            return q.Rotate(prevDir).Normalized;
        }

        private static ChainQuat AlignUp(ChainQuat q, ChainVec3 targetUp)
        {
            ChainQuat nq = q.Normalized;
            ChainVec3 curUp = nq.Rotate(ChainVec3.Up);
            return ChainQuat.Multiply(ChainQuat.FromToRotation(curUp, targetUp), nq).Normalized;
        }

        private void ComputeOutputs(ChainQuat rigWorldRot, ChainVec3 gripUp, bool initializeTwist, bool applyTwistSpring)
        {
            ChainQuat runningRot = rigWorldRot.Normalized;
            ChainVec3 runningAxis = gripUp;

            for (int i = 0; i <= _linkCount; ++i)
            {
                ChainVec3 seg = NodePos[i + 1] - NodePos[i];
                ChainVec3 segDir = seg.Length > 1e-6f ? seg / seg.Length : runningAxis;
                ChainQuat spatialRot = AlignUp(ChainQuat.Multiply(ChainQuat.FromToRotation(runningAxis, segDir), runningRot), segDir);

                ChainQuat outRot;
                if (initializeTwist || i == 0)
                {
                    outRot = spatialRot;
                }
                else
                {
                    ChainQuat transported = AlignUp(ChainQuat.Multiply(ChainQuat.FromToRotation(_prevSegDir[i], segDir), _prevSegRot[i]), segDir);
                    if (applyTwistSpring)
                    {
                        ChainVec3 refX = transported.Rotate(ChainVec3.Right);
                        ChainVec3 tgtX = spatialRot.Rotate(ChainVec3.Right);
                        float cosA = Math.Clamp(ChainVec3.Dot(refX, tgtX), -1f, 1f);
                        float sinA = ChainVec3.Dot(segDir, ChainVec3.Cross(refX, tgtX));
                        float twistRad = MathF.Atan2(sinA, cosA);
                        float maxStep = NunchakuChainPolicy.MaxTwistFollowDegPerStep * (MathF.PI / 180f);
                        float stepTwist = Math.Clamp(twistRad * NunchakuChainPolicy.TwistFollowBlend, -maxStep, maxStep);
                        outRot = AlignUp(ChainQuat.Multiply(ChainQuat.FromAxisAngle(segDir, stepTwist), transported), segDir);
                    }
                    else
                    {
                        outRot = transported;
                    }
                }

                _prevSegDir[i] = segDir;
                _prevSegRot[i] = outRot;
                runningRot = outRot;
                runningAxis = segDir;

                if (i < _linkCount)
                {
                    LinkWorldPos[i] = ChainVec3.Lerp(NodePos[i], NodePos[i + 1], _linkLerpT[i]);
                    LinkWorldRot[i] = outRot;
                }
                else
                {
                    FarHandleWorldPos = NodePos[i];
                    FarHandleWorldRot = outRot;
                    FarHandleTipWorldPos = FarHandleWorldPos + outRot.Rotate(ChainVec3.Up) * (_segmentLengths[i] * _scale);
                }
            }
        }
    }

    internal sealed class NunchakuSoftChainTracker
    {
        private readonly HashSet<long> _activeRigs = new();
        private readonly HashSet<long> _cachedMeshes = new();

        internal int ActiveRigCount => _activeRigs.Count;
        internal int CachedMeshCount => _cachedMeshes.Count;
        internal int FaultCount { get; private set; }
        internal bool IsTripped => FaultCount >= NunchakuChainPolicy.MaxSoftChainFaults;

        internal bool AttachRig(long rigId, long meshId)
        {
            if (IsTripped || rigId == 0 || meshId == 0) return false;
            _cachedMeshes.Add(meshId);
            return _activeRigs.Add(rigId);
        }

        internal bool DetachRig(long rigId) => _activeRigs.Remove(rigId);

        internal void RecordFault()
        {
            ++FaultCount;
            if (IsTripped) _activeRigs.Clear();
        }

        internal void RetireSession(bool clearMeshes)
        {
            _activeRigs.Clear();
            if (clearMeshes) _cachedMeshes.Clear();
        }

        internal void ResetAll()
        {
            _activeRigs.Clear();
            _cachedMeshes.Clear();
            FaultCount = 0;
        }
    }
}
