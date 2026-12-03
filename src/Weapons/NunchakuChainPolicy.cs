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
            if (dot > 0.99999f) return Identity;

            if (dot < -0.99999f)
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
        internal const int ConstraintIterations = 6;
        internal const float MinStepDt = 1e-4f;
        internal const float MaxStepDt = 0.05f;
        internal const float TeleportThreshold = 2.0f;

        internal const float GripCapsuleStartY = -0.72f;
        internal const float GripCapsuleEndY = -0.26f;
        internal const float GripCapsuleRadius = 0.065f;

        internal const float IdleFoldBias = 1.6f;
        internal const float IdleSpeedThreshold = 0.5f;
        internal const int MaxSoftChainFaults = 3;
    }

    internal sealed class NunchakuPartMeshData
    {
        internal ChainVec3[] Vertices { get; init; } = Array.Empty<ChainVec3>();
        internal ChainVec3[] Normals { get; init; } = Array.Empty<ChainVec3>();
        internal ChainVec4[] Tangents { get; init; } = Array.Empty<ChainVec4>();
        internal ChainVec2[] UVs { get; init; } = Array.Empty<ChainVec2>();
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
            int[] triangles)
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

            NunchakuPartMeshData BuildPart(IReadOnlyList<ComponentBucket> parts, float pivotOffsetY, float restCenterY)
            {
                var remap = new Dictionary<int, int>();
                var outVerts = new List<ChainVec3>();
                var outNormals = hasNormals ? new List<ChainVec3>() : null;
                var outTangents = hasTangents ? new List<ChainVec4>() : null;
                var outUvs = hasUvs ? new List<ChainVec2>() : null;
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

            _invMass = new float[nodeCount];
            _invMass[0] = 0f;
            for (int i = 1; i < _linkCount; ++i)
                _invMass[i] = 1.0f;
            _invMass[_linkCount] = 0.6f;
            _invMass[_linkCount + 1] = 0.35f;
        }

        internal void Reset(ChainVec3 rigWorldPos, ChainQuat rigWorldRot)
        {
            if (!rigWorldPos.IsFinite || !rigWorldRot.IsFinite) return;

            ChainQuat rot = rigWorldRot.Normalized;
            ChainVec3 anchor0 = rigWorldPos + rot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripAnchorY, 0f));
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
                NodePos[i + 1] = NodePos[i] + clampedDir * _segmentLengths[i];
                NodePrevPos[i + 1] = NodePos[i + 1];
                prevDir = clampedDir;
            }

            ApplyGripCapsulePushOut(rigWorldPos, rot);
            EnforceFinalPoseConstraints(anchor0, gripUp);

            for (int i = 0; i < NodePos.Length; ++i)
                NodePrevPos[i] = NodePos[i];

            Initialized = true;
            ComputeOutputs(rot, gripUp);
        }

        internal void Step(ChainVec3 rigWorldPos, ChainQuat rigWorldRot, float dt)
        {
            if (!rigWorldPos.IsFinite || !rigWorldRot.IsFinite || !float.IsFinite(dt))
                return;

            ChainQuat rot = rigWorldRot.Normalized;
            if (!Initialized)
            {
                Reset(rigWorldPos, rot);
                return;
            }

            if (dt <= NunchakuChainPolicy.MinStepDt || dt > 0.2f)
                return;

            float stepDt = MathF.Min(dt, NunchakuChainPolicy.MaxStepDt);
            ChainVec3 anchor0 = rigWorldPos + rot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripAnchorY, 0f));
            ChainVec3 gripUp = rot.Rotate(ChainVec3.Up).Normalized;

            if (ChainVec3.Distance(anchor0, NodePos[0]) > NunchakuChainPolicy.TeleportThreshold)
            {
                Reset(rigWorldPos, rot);
                return;
            }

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

            NodePrevPos[0] = NodePos[0];
            NodePos[0] = anchor0;

            for (int iter = 0; iter < NunchakuChainPolicy.ConstraintIterations; ++iter)
            {
                NodePos[0] = anchor0;
                SolveDistanceConstraints();
                ApplyAngleClamps(gripUp);
                ApplyGripCapsulePushOut(rigWorldPos, rot);
            }

            EnforceFinalPoseConstraints(anchor0, gripUp);
            ApplyGripCapsulePushOut(rigWorldPos, rot);
            EnforceFinalPoseConstraints(anchor0, gripUp);

            for (int i = 0; i < NodePos.Length; ++i)
            {
                if (!NodePos[i].IsFinite)
                {
                    Reset(rigWorldPos, rot);
                    return;
                }
            }

            ComputeOutputs(rot, gripUp);
        }

        private void SolveDistanceConstraints()
        {
            for (int i = 0; i < _segmentLengths.Length; ++i)
            {
                ChainVec3 a = NodePos[i];
                ChainVec3 b = NodePos[i + 1];
                ChainVec3 delta = b - a;
                float dist = delta.Length;
                float target = _segmentLengths[i];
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
                NodePos[i + 1] = NodePos[i] + clamped * (segLen > 1e-6f ? segLen : _segmentLengths[i]);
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
                NodePos[i + 1] = NodePos[i] + clamped * _segmentLengths[i];
            }
        }

        private void ApplyGripCapsulePushOut(ChainVec3 rigWorldPos, ChainQuat rigWorldRot)
        {
            ChainVec3 capA = rigWorldPos + rigWorldRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleStartY, 0f));
            ChainVec3 capB = rigWorldPos + rigWorldRot.Rotate(new ChainVec3(0f, NunchakuChainPolicy.GripCapsuleEndY, 0f));
            ChainVec3 ab = capB - capA;
            float abLenSq = ab.LengthSquared;
            if (abLenSq <= 1e-8f) return;

            for (int i = 2; i < NodePos.Length; ++i)
            {
                ChainVec3 p = NodePos[i];
                float t = Math.Clamp(ChainVec3.Dot(p - capA, ab) / abLenSq, 0f, 1f);
                ChainVec3 closest = capA + ab * t;
                ChainVec3 diff = p - closest;
                float dist = diff.Length;
                if (dist < NunchakuChainPolicy.GripCapsuleRadius)
                {
                    ChainVec3 pushDir = dist > 1e-6f
                        ? diff / dist
                        : rigWorldRot.Rotate(ChainVec3.Forward).Normalized;
                    NodePos[i] = closest + pushDir * NunchakuChainPolicy.GripCapsuleRadius;
                }
            }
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

        private void ComputeOutputs(ChainQuat rigWorldRot, ChainVec3 gripUp)
        {
            ChainQuat runningRot = rigWorldRot.Normalized;
            ChainVec3 runningAxis = gripUp;

            for (int i = 0; i <= _linkCount; ++i)
            {
                ChainVec3 seg = NodePos[i + 1] - NodePos[i];
                ChainVec3 segDir = seg.Length > 1e-6f ? seg / seg.Length : runningAxis;
                runningRot = ChainQuat.Multiply(ChainQuat.FromToRotation(runningAxis, segDir), runningRot).Normalized;
                runningAxis = segDir;

                if (i < _linkCount)
                {
                    LinkWorldPos[i] = ChainVec3.Lerp(NodePos[i], NodePos[i + 1], _linkLerpT[i]);
                    LinkWorldRot[i] = runningRot;
                }
                else
                {
                    FarHandleWorldPos = NodePos[i];
                    FarHandleWorldRot = runningRot;
                    FarHandleTipWorldPos = NodePos[i + 1];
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
