using System;
using System.Collections.Generic;

namespace NRFWExotics
{
    internal readonly struct WhipVec3
    {
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;

        internal static readonly WhipVec3 Zero = new(0f, 0f, 0f);
        internal static readonly WhipVec3 Up = new(0f, 1f, 0f);
        internal static readonly WhipVec3 Down = new(0f, -1f, 0f);
        internal static readonly WhipVec3 Forward = new(0f, 0f, 1f);
        internal static readonly WhipVec3 Right = new(1f, 0f, 0f);

        internal WhipVec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);
        internal float LengthSquared => X * X + Y * Y + Z * Z;
        internal float Length => MathF.Sqrt(LengthSquared);

        internal WhipVec3 Normalized
        {
            get
            {
                float len = Length;
                return len > 1e-6f ? new WhipVec3(X / len, Y / len, Z / len) : Zero;
            }
        }

        public static WhipVec3 operator +(WhipVec3 a, WhipVec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static WhipVec3 operator -(WhipVec3 a, WhipVec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static WhipVec3 operator -(WhipVec3 a) => new(-a.X, -a.Y, -a.Z);
        public static WhipVec3 operator *(WhipVec3 a, float s) => new(a.X * s, a.Y * s, a.Z * s);
        public static WhipVec3 operator *(float s, WhipVec3 a) => new(a.X * s, a.Y * s, a.Z * s);
        public static WhipVec3 operator /(WhipVec3 a, float s) => new(a.X / s, a.Y / s, a.Z / s);

        internal static float Dot(WhipVec3 a, WhipVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        internal static WhipVec3 Cross(WhipVec3 a, WhipVec3 b) =>
            new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        internal static float Distance(WhipVec3 a, WhipVec3 b) => (a - b).Length;

        internal static WhipVec3 Lerp(WhipVec3 a, WhipVec3 b, float t)
        {
            float c = Math.Clamp(t, 0f, 1f);
            return new WhipVec3(
                a.X + (b.X - a.X) * c,
                a.Y + (b.Y - a.Y) * c,
                a.Z + (b.Z - a.Z) * c);
        }
    }

    internal readonly struct WhipQuat
    {
        internal readonly float X;
        internal readonly float Y;
        internal readonly float Z;
        internal readonly float W;

        internal static readonly WhipQuat Identity = new(0f, 0f, 0f, 1f);

        internal WhipQuat(float x, float y, float z, float w)
        {
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z) && float.IsFinite(W);

        internal WhipQuat Normalized
        {
            get
            {
                float lenSq = X * X + Y * Y + Z * Z + W * W;
                if (lenSq <= 1e-12f || !float.IsFinite(lenSq)) return Identity;
                float inv = 1f / MathF.Sqrt(lenSq);
                return new WhipQuat(X * inv, Y * inv, Z * inv, W * inv);
            }
        }

        internal static WhipQuat Inverse(WhipQuat q)
        {
            float lenSq = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
            if (lenSq <= 1e-12f || !float.IsFinite(lenSq)) return Identity;
            float inv = 1f / lenSq;
            return new WhipQuat(-q.X * inv, -q.Y * inv, -q.Z * inv, q.W * inv);
        }

        internal static WhipQuat Multiply(WhipQuat a, WhipQuat b) =>
            new(
                a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        public static WhipQuat operator *(WhipQuat a, WhipQuat b) => Multiply(a, b);

        internal WhipVec3 Rotate(WhipVec3 v)
        {
            float tx = 2f * (Y * v.Z - Z * v.Y);
            float ty = 2f * (Z * v.X - X * v.Z);
            float tz = 2f * (X * v.Y - Y * v.X);
            return new WhipVec3(
                v.X + W * tx + (Y * tz - Z * ty),
                v.Y + W * ty + (Z * tx - X * tz),
                v.Z + W * tz + (X * ty - Y * tx));
        }

        internal static WhipQuat FromAxisAngle(WhipVec3 axis, float radians)
        {
            WhipVec3 n = axis.Normalized;
            if (n.LengthSquared <= 1e-12f) return Identity;
            float half = radians * 0.5f;
            float s = MathF.Sin(half);
            return new WhipQuat(n.X * s, n.Y * s, n.Z * s, MathF.Cos(half)).Normalized;
        }

        internal static WhipQuat FromToRotation(WhipVec3 fromDir, WhipVec3 toDir)
        {
            WhipVec3 f = fromDir.Normalized;
            WhipVec3 t = toDir.Normalized;
            if (f.LengthSquared <= 1e-12f || t.LengthSquared <= 1e-12f) return Identity;

            float dot = Math.Clamp(WhipVec3.Dot(f, t), -1f, 1f);
            if (dot > 0.9999999f) return Identity;

            if (dot < -0.999999f)
            {
                WhipVec3 ortho = WhipVec3.Cross(WhipVec3.Right, f);
                if (ortho.LengthSquared < 1e-6f)
                    ortho = WhipVec3.Cross(WhipVec3.Forward, f);
                ortho = ortho.Normalized;
                return new WhipQuat(ortho.X, ortho.Y, ortho.Z, 0f);
            }

            WhipVec3 c = WhipVec3.Cross(f, t);
            return new WhipQuat(c.X, c.Y, c.Z, 1f + dot).Normalized;
        }

        internal static WhipQuat FromBasis(WhipVec3 xAxis, WhipVec3 yAxis, WhipVec3 zAxis)
        {
            float m00 = xAxis.X, m01 = yAxis.X, m02 = zAxis.X;
            float m10 = xAxis.Y, m11 = yAxis.Y, m12 = zAxis.Y;
            float m20 = xAxis.Z, m21 = yAxis.Z, m22 = zAxis.Z;
            float trace = m00 + m11 + m22;
            float x, y, z, w;
            if (trace > 0f)
            {
                float s = MathF.Sqrt(trace + 1f) * 2f;
                w = 0.25f * s;
                x = (m21 - m12) / s;
                y = (m02 - m20) / s;
                z = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = MathF.Sqrt(1f + m00 - m11 - m22) * 2f;
                w = (m21 - m12) / s;
                x = 0.25f * s;
                y = (m01 + m10) / s;
                z = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = MathF.Sqrt(1f + m11 - m00 - m22) * 2f;
                w = (m02 - m20) / s;
                x = (m01 + m10) / s;
                y = 0.25f * s;
                z = (m12 + m21) / s;
            }
            else
            {
                float s = MathF.Sqrt(1f + m22 - m00 - m11) * 2f;
                w = (m10 - m01) / s;
                x = (m02 + m20) / s;
                y = (m12 + m21) / s;
                z = 0.25f * s;
            }
            return new WhipQuat(x, y, z, w).Normalized;
        }
    }

    internal readonly struct WhipMat4
    {
        internal readonly float M00, M01, M02, M03;
        internal readonly float M10, M11, M12, M13;
        internal readonly float M20, M21, M22, M23;
        internal readonly float M30, M31, M32, M33;

        internal WhipMat4(
            float m00, float m01, float m02, float m03,
            float m10, float m11, float m12, float m13,
            float m20, float m21, float m22, float m23,
            float m30, float m31, float m32, float m33)
        {
            M00 = m00; M01 = m01; M02 = m02; M03 = m03;
            M10 = m10; M11 = m11; M12 = m12; M13 = m13;
            M20 = m20; M21 = m21; M22 = m22; M23 = m23;
            M30 = m30; M31 = m31; M32 = m32; M33 = m33;
        }

        internal bool IsFinite =>
            float.IsFinite(M00) && float.IsFinite(M01) && float.IsFinite(M02) && float.IsFinite(M03) &&
            float.IsFinite(M10) && float.IsFinite(M11) && float.IsFinite(M12) && float.IsFinite(M13) &&
            float.IsFinite(M20) && float.IsFinite(M21) && float.IsFinite(M22) && float.IsFinite(M23) &&
            float.IsFinite(M30) && float.IsFinite(M31) && float.IsFinite(M32) && float.IsFinite(M33);
    }

    internal enum WhipActionState
    {
        Sheathed = 0,
        Idle = 1,
        Walking = 2,
        Running = 3,
        Attacking = 4,
    }

    internal readonly struct WhipMotionContext
    {
        internal readonly WhipVec3 HeroPos;
        internal readonly bool HasHeroPos;
        internal readonly float FloorY;
        internal readonly bool HasFloorY;
        internal readonly bool IsAttackActive;

        internal WhipMotionContext(WhipVec3 heroPos, bool hasHeroPos, float floorY, bool hasFloorY, bool isAttackActive)
        {
            HeroPos = heroPos;
            HasHeroPos = hasHeroPos;
            FloorY = floorY;
            HasFloorY = hasFloorY;
            IsAttackActive = isAttackActive;
        }
    }

    internal readonly struct WhipTelemetryFrame
    {
        internal readonly WhipActionState State;
        internal readonly float HeroSpeedXZ;
        internal readonly float RelHandSpeed;
        internal readonly float HandAngSpeed;
        internal readonly bool AttackActive;
        internal readonly WhipVec3 HeroPos;
        internal readonly WhipVec3 HandPos;
        internal readonly float FloorY;
        internal readonly WhipVec3 TipPos;
        internal readonly float TipRelY;
        internal readonly float TipStepDelta;
        internal readonly float TipVelY;
        internal readonly int GroundedNodes;
        internal readonly float LashDrive;
        internal readonly bool BounceSpike;

        internal WhipTelemetryFrame(
            WhipActionState state,
            float heroSpeedXZ,
            float relHandSpeed,
            float handAngSpeed,
            bool attackActive,
            WhipVec3 heroPos,
            WhipVec3 handPos,
            float floorY,
            WhipVec3 tipPos,
            float tipRelY,
            float tipStepDelta,
            float tipVelY,
            int groundedNodes,
            float lashDrive,
            bool bounceSpike)
        {
            State = state;
            HeroSpeedXZ = heroSpeedXZ;
            RelHandSpeed = relHandSpeed;
            HandAngSpeed = handAngSpeed;
            AttackActive = attackActive;
            HeroPos = heroPos;
            HandPos = handPos;
            FloorY = floorY;
            TipPos = tipPos;
            TipRelY = tipRelY;
            TipStepDelta = tipStepDelta;
            TipVelY = tipVelY;
            GroundedNodes = groundedNodes;
            LashDrive = lashDrive;
            BounceSpike = bounceSpike;
        }
    }

    internal sealed class WhipRigSpec
    {
        internal WhipVec3[] RestPositions { get; init; } = Array.Empty<WhipVec3>();
        internal WhipQuat[] RestRotations { get; init; } = Array.Empty<WhipQuat>();
        internal float[] SegmentLengths { get; init; } = Array.Empty<float>();
        internal float TotalCordLength { get; init; }
    }

    internal static class PlagueWhipPhysicsPolicy
    {
        // Verified offline from public 22928553 whipAView.prefab (whipA_MDL, 1724 verts, 2494 tris, 32 bindposes).
        internal const int ExpectedBoneCount = 32;
        internal const int CordBoneCount = 31;
        internal const int HandleBoneIndex = 31;
        internal const float TipRestY = 3.25f;

        internal const int TrailStartBoneIndex = 14;
        internal const int TrailEndBoneIndex = 30;
        internal const int EnchantAnchorBoneIndex = 17;

        internal const int MaxWhipRigFaults = 3;
        internal const int ConstraintIterations = 8;
        internal const int MaxSubSteps = 6;

        internal const float MinStepDt = 1e-5f;
        internal const float MaxSubStepDt = 1f / 60f;
        internal const float MaxClampedFrameDt = 0.5f;
        internal const float TeleportThreshold = 6.0f;

        internal const float GravityY = -22.0f;
        internal const float GroundDropOffset = 0.92f;
        internal const float FloorYOffsetFromFeet = 0.04f;
        internal const float PelvisToFeetOffset = 0.90f;
        internal const float GroundContactHorizontalDrag = 0.93f;
        internal const float MaxSegmentBendDeg = 32.0f;
        internal const float AirBendRelaxation = 0.35f;
        internal const float IdleDampingRoot = 0.86f;
        internal const float IdleDampingTip = 0.89f;
        internal const float LashDampingRoot = 0.92f;
        internal const float LashDampingTip = 0.945f;
        internal const float WalkUpwardVelDamp = 0.55f;
        internal const float WalkTrailDragScale = 0.35f;
        internal const float FloorSettleBlend = 0.78f;
        internal const float IdleSleepSpeedThreshold = 0.18f;
        internal const float IdleSleepBlend = 0.45f;
        internal const float SheathDamping = 0.72f;
        internal const float TwistFollowBlend = 0.16f;
        internal const float MaxTwistDegPerStep = 10.0f;

        internal const float HandleCapsuleMinY = -0.26f;
        internal const float HandleCapsuleMaxY = 0.16f;
        internal const float HandleCapsuleRadius = 0.065f;

        internal static WhipActionState ClassifyActionState(
            bool isSheathed,
            bool isAttackActive,
            float heroSpeedXZ,
            float relHandSpeed,
            float handAngSpeed)
        {
            if (isSheathed)
                return WhipActionState.Sheathed;
            if (isAttackActive || (relHandSpeed > 6.0f && handAngSpeed > 9.0f))
                return WhipActionState.Attacking;
            if (heroSpeedXZ >= 4.2f)
                return WhipActionState.Running;
            if (heroSpeedXZ >= 0.30f)
                return WhipActionState.Walking;
            return WhipActionState.Idle;
        }

        internal static float ComputeAttackLashDrive(WhipActionState state, float relHandSpeed, float handAngSpeed)
        {
            if (state != WhipActionState.Attacking)
                return 0f;
            float speedTerm = MathF.Max(0f, relHandSpeed - 2.0f) / 7.5f;
            float angTerm = MathF.Max(0f, handAngSpeed - 3.5f) / 10.0f;
            return Math.Clamp(0.25f + speedTerm + angTerm, 0.25f, 1.0f);
        }

        internal static float ComputeUniformWhipScale(float scaleX, float scaleY, float scaleZ)
        {
            if (float.IsFinite(scaleY) && MathF.Abs(scaleY) > 1e-4f)
                return MathF.Abs(scaleY);
            float maxAbs = MathF.Max(
                float.IsFinite(scaleX) ? MathF.Abs(scaleX) : 0f,
                float.IsFinite(scaleZ) ? MathF.Abs(scaleZ) : 0f);
            return maxAbs > 1e-4f ? maxAbs : 1f;
        }

        internal static WhipVec3 ComputeCompensatingLocalScale(float worldScale, float scaleX, float scaleY, float scaleZ)
        {
            float safeWorld = float.IsFinite(worldScale) && worldScale > 1e-4f ? worldScale : 1f;
            float Comp(float axis) => float.IsFinite(axis) && MathF.Abs(axis) > 1e-4f ? safeWorld / axis : 1f;
            return new WhipVec3(Comp(scaleX), Comp(scaleY), Comp(scaleZ));
        }

        internal static bool TryParseBindPoseBones(IReadOnlyList<WhipMat4> bindPoses, out WhipRigSpec spec, out string error)
        {
            spec = null;
            if (bindPoses == null || bindPoses.Count != ExpectedBoneCount)
            {
                error = $"expected {ExpectedBoneCount} bindPoses, got {bindPoses?.Count ?? 0}";
                return false;
            }

            var restPos = new WhipVec3[ExpectedBoneCount];
            var restRot = new WhipQuat[ExpectedBoneCount];
            for (int i = 0; i < ExpectedBoneCount; ++i)
            {
                WhipMat4 m = bindPoses[i];
                if (!m.IsFinite)
                {
                    error = $"non-finite bindPose at bone {i}";
                    return false;
                }

                // Unity bindPose = inverse(boneToMesh). Bone rest position = -R^T * t; bone basis axes = rows of R.
                float px = -(m.M00 * m.M03 + m.M10 * m.M13 + m.M20 * m.M23);
                float py = -(m.M01 * m.M03 + m.M11 * m.M13 + m.M21 * m.M23);
                float pz = -(m.M02 * m.M03 + m.M12 * m.M13 + m.M22 * m.M23);
                restPos[i] = new WhipVec3(px, py, pz);

                var xAxis = new WhipVec3(m.M00, m.M01, m.M02).Normalized;
                var yAxis = new WhipVec3(m.M10, m.M11, m.M12).Normalized;
                var zAxis = new WhipVec3(m.M20, m.M21, m.M22).Normalized;
                restRot[i] = WhipQuat.FromBasis(xAxis, yAxis, zAxis);
            }

            if (restPos[HandleBoneIndex].Length > 0.05f)
            {
                error = $"handle bone {HandleBoneIndex} not at origin (len={restPos[HandleBoneIndex].Length:F3})";
                return false;
            }
            if (restPos[0].Y < 0.10f || restPos[0].Y > 0.25f)
            {
                error = $"cord base bone 0 Y out of range: {restPos[0].Y:F3}";
                return false;
            }
            if (restPos[CordBoneCount - 1].Y < 3.00f || restPos[CordBoneCount - 1].Y > 3.25f)
            {
                error = $"cord tip bone {CordBoneCount - 1} Y out of range: {restPos[CordBoneCount - 1].Y:F3}";
                return false;
            }

            var segLens = new float[CordBoneCount];
            float totalLen = 0f;
            for (int i = 0; i < CordBoneCount - 1; ++i)
            {
                if (restPos[i + 1].Y <= restPos[i].Y + 0.02f)
                {
                    error = $"non-monotonic bone Y between {i} ({restPos[i].Y:F3}) and {i + 1} ({restPos[i + 1].Y:F3})";
                    return false;
                }
                float len = WhipVec3.Distance(restPos[i], restPos[i + 1]);
                if (len < 0.02f)
                {
                    error = $"degenerate segment {i} len={len:F4}";
                    return false;
                }
                segLens[i] = len;
                totalLen += len;
            }

            float tipLen = MathF.Max(0.05f, TipRestY - restPos[CordBoneCount - 1].Y);
            segLens[CordBoneCount - 1] = tipLen;
            totalLen += tipLen;

            spec = new WhipRigSpec
            {
                RestPositions = restPos,
                RestRotations = restRot,
                SegmentLengths = segLens,
                TotalCordLength = totalLen,
            };
            error = null;
            return true;
        }
    }

    internal sealed class WhipPhysicsSolver
    {
        private readonly WhipRigSpec _spec;
        private readonly int _nodeCount;
        private readonly float _cosMaxBend;

        internal readonly WhipVec3[] NodePos;
        private readonly WhipVec3[] _prevNodePos;
        private readonly WhipVec3[] _prevSegDir;
        private readonly WhipQuat[] _prevSegRot;

        internal readonly WhipVec3[] BoneWorldPos = new WhipVec3[PlagueWhipPhysicsPolicy.ExpectedBoneCount];
        internal readonly WhipQuat[] BoneWorldRot = new WhipQuat[PlagueWhipPhysicsPolicy.ExpectedBoneCount];
        internal WhipVec3 TipWorldPos { get; private set; }
        internal WhipActionState CurrentState { get; private set; } = WhipActionState.Idle;
        internal WhipTelemetryFrame LastTelemetry { get; private set; }
        internal int WalkBounceCount { get; private set; }

        private WhipVec3 _prevRigPos;
        private WhipQuat _prevRigRot = WhipQuat.Identity;
        private WhipVec3 _prevAnchor0;
        private WhipVec3 _prevHeroPos;
        private bool _hasPrevHeroPos;
        private float _smoothedFloorY;
        private bool _hasSmoothedFloorY;
        private WhipVec3 _prevTipPos;
        private float _prevTipVelY;
        private bool _hasPrevTip;
        private bool _initialized;

        internal WhipPhysicsSolver(WhipRigSpec spec)
        {
            _spec = spec ?? throw new ArgumentNullException(nameof(spec));
            if (spec.RestPositions.Length != PlagueWhipPhysicsPolicy.ExpectedBoneCount ||
                spec.SegmentLengths.Length != PlagueWhipPhysicsPolicy.CordBoneCount)
                throw new ArgumentException("Invalid WhipRigSpec dimensions", nameof(spec));

            _nodeCount = PlagueWhipPhysicsPolicy.CordBoneCount + 1; // 31 cord bones + tip node
            NodePos = new WhipVec3[_nodeCount];
            _prevNodePos = new WhipVec3[_nodeCount];
            _prevSegDir = new WhipVec3[PlagueWhipPhysicsPolicy.CordBoneCount];
            _prevSegRot = new WhipQuat[PlagueWhipPhysicsPolicy.CordBoneCount];

            float maxRad = PlagueWhipPhysicsPolicy.MaxSegmentBendDeg * (MathF.PI / 180f);
            _cosMaxBend = MathF.Cos(maxRad);
        }

        internal void Reset(WhipVec3 rigPos, WhipQuat rigRot, float worldScale, bool isSheathed, WhipMotionContext ctx = default)
        {
            WhipVec3 safePos = rigPos.IsFinite ? rigPos : WhipVec3.Zero;
            WhipQuat safeRot = rigRot.IsFinite ? rigRot.Normalized : WhipQuat.Identity;
            float safeScale = float.IsFinite(worldScale) && worldScale > 1e-4f ? worldScale : 1f;

            WhipVec3 anchor0 = safePos + safeRot.Rotate(_spec.RestPositions[0]) * safeScale;
            float minFloorY = ctx.HasFloorY && float.IsFinite(ctx.FloorY)
                ? ctx.FloorY
                : anchor0.Y - PlagueWhipPhysicsPolicy.GroundDropOffset * safeScale;
            _smoothedFloorY = minFloorY;
            _hasSmoothedFloorY = true;

            if (isSheathed)
            {
                for (int i = 0; i < _nodeCount; ++i)
                {
                    WhipVec3 target = ComputeSheathedTarget(safePos, safeRot, safeScale, i);
                    NodePos[i] = target;
                    _prevNodePos[i] = target;
                }
            }
            else
            {
                // Start softly draped downward/forward rather than a straight rigid vertical stick.
                WhipVec3 forwardOut = safeRot.Rotate(WhipVec3.Up).Normalized;
                WhipVec3 sideBias = safeRot.Rotate(WhipVec3.Forward).Normalized;
                NodePos[0] = anchor0;
                _prevNodePos[0] = anchor0;

                for (int i = 1; i < _nodeCount; ++i)
                {
                    float t = i / (float)(_nodeCount - 1);
                    float segLen = _spec.SegmentLengths[i - 1] * safeScale;
                    WhipVec3 dir = (WhipVec3.Down * (0.65f + 0.35f * t) + forwardOut * (0.45f * (1f - t)) + sideBias * (0.18f * MathF.Sin(t * MathF.PI))).Normalized;
                    if (dir.LengthSquared <= 1e-6f) dir = WhipVec3.Down;
                    WhipVec3 p = NodePos[i - 1] + dir * segLen;
                    if (p.Y < minFloorY)
                        p = new WhipVec3(p.X, minFloorY, p.Z);
                    NodePos[i] = p;
                    _prevNodePos[i] = p;
                }
            }

            _prevRigPos = safePos;
            _prevRigRot = safeRot;
            _prevAnchor0 = anchor0;
            _hasPrevHeroPos = ctx.HasHeroPos && ctx.HeroPos.IsFinite;
            _prevHeroPos = _hasPrevHeroPos ? ctx.HeroPos : default;
            _initialized = true;
            CurrentState = isSheathed ? WhipActionState.Sheathed : WhipActionState.Idle;
            ResetFrameOrientationCache(safeRot);
            ComputeOutputs(safePos, safeRot, safeScale, resetTransport: true);
            _prevTipPos = TipWorldPos;
            _prevTipVelY = 0f;
            _hasPrevTip = true;
            LastTelemetry = new WhipTelemetryFrame(
                CurrentState, 0f, 0f, 0f, ctx.IsAttackActive,
                _hasPrevHeroPos ? ctx.HeroPos : safePos, anchor0, minFloorY,
                TipWorldPos, TipWorldPos.Y - minFloorY, 0f, 0f,
                CountGroundedNodes(minFloorY, safeScale), 0f, false);
        }

        internal void Step(WhipVec3 rigPos, WhipQuat rigRot, float dt, float worldScale, bool isSheathed) =>
            Step(rigPos, rigRot, dt, worldScale, isSheathed, default);

        internal void Step(WhipVec3 rigPos, WhipQuat rigRot, float dt, float worldScale, bool isSheathed, WhipMotionContext ctx)
        {
            if (!rigPos.IsFinite || !rigRot.IsFinite || !float.IsFinite(worldScale) || worldScale <= 1e-4f)
                return;

            WhipQuat safeRot = rigRot.Normalized;
            if (!_initialized)
            {
                Reset(rigPos, safeRot, worldScale, isSheathed, ctx);
                return;
            }

            WhipVec3 anchor0 = rigPos + safeRot.Rotate(_spec.RestPositions[0]) * worldScale;
            if (ctx.HasFloorY && float.IsFinite(ctx.FloorY))
            {
                float alpha = !float.IsFinite(dt) || dt <= PlagueWhipPhysicsPolicy.MinStepDt
                    ? 1f
                    : 1f - MathF.Exp(-12.0f * Math.Min(dt, PlagueWhipPhysicsPolicy.MaxClampedFrameDt));
                _smoothedFloorY = _hasSmoothedFloorY ? _smoothedFloorY + (ctx.FloorY - _smoothedFloorY) * alpha : ctx.FloorY;
                _hasSmoothedFloorY = true;
            }
            else
            {
                float rawHandFloor = anchor0.Y - PlagueWhipPhysicsPolicy.GroundDropOffset * worldScale;
                float alpha = !float.IsFinite(dt) || dt <= PlagueWhipPhysicsPolicy.MinStepDt
                    ? 0f
                    : 1f - MathF.Exp(-1.5f * Math.Min(dt, PlagueWhipPhysicsPolicy.MaxClampedFrameDt));
                _smoothedFloorY = _hasSmoothedFloorY ? _smoothedFloorY + (rawHandFloor - _smoothedFloorY) * alpha : rawHandFloor;
                _hasSmoothedFloorY = true;
            }
            float minFloorY = _smoothedFloorY;

            if (!float.IsFinite(dt) || dt <= PlagueWhipPhysicsPolicy.MinStepDt)
            {
                ApplyStaticAnchorAndConstraints(rigPos, safeRot, anchor0, worldScale, isSheathed, minFloorY);
                ComputeOutputs(rigPos, safeRot, worldScale, resetTransport: false);
                return;
            }

            float jump = WhipVec3.Distance(anchor0, _prevAnchor0);
            if (jump > PlagueWhipPhysicsPolicy.TeleportThreshold * worldScale || dt > PlagueWhipPhysicsPolicy.MaxClampedFrameDt)
            {
                Reset(rigPos, safeRot, worldScale, isSheathed, ctx);
                return;
            }

            float clampedDt = Math.Min(dt, PlagueWhipPhysicsPolicy.MaxClampedFrameDt);
            WhipVec3 heroVel = default;
            float heroSpeedXZ = 0f;
            float relHandSpeed = jump / clampedDt;
            if (ctx.HasHeroPos && ctx.HeroPos.IsFinite)
            {
                if (_hasPrevHeroPos)
                {
                    WhipVec3 hDelta = ctx.HeroPos - _prevHeroPos;
                    heroVel = hDelta / clampedDt;
                    heroSpeedXZ = MathF.Sqrt(heroVel.X * heroVel.X + heroVel.Z * heroVel.Z);
                    relHandSpeed = ((anchor0 - _prevAnchor0) - hDelta).Length / clampedDt;
                }
                _prevHeroPos = ctx.HeroPos;
                _hasPrevHeroPos = true;
            }
            else
            {
                _hasPrevHeroPos = false;
            }

            float qDot = MathF.Abs(safeRot.X * _prevRigRot.X + safeRot.Y * _prevRigRot.Y + safeRot.Z * _prevRigRot.Z + safeRot.W * _prevRigRot.W);
            float handAngSpeed = (2f * MathF.Acos(Math.Clamp(qDot, 0f, 1f))) / clampedDt;

            WhipActionState state = PlagueWhipPhysicsPolicy.ClassifyActionState(
                isSheathed, ctx.IsAttackActive, heroSpeedXZ, relHandSpeed, handAngSpeed);
            CurrentState = state;

            if (state == WhipActionState.Sheathed)
            {
                StepSheathed(rigPos, safeRot, anchor0, clampedDt, worldScale, minFloorY);
                _prevRigPos = rigPos;
                _prevRigRot = safeRot;
                _prevAnchor0 = anchor0;
                ComputeOutputs(rigPos, safeRot, worldScale, resetTransport: false);
                RecordTelemetry(state, heroSpeedXZ, relHandSpeed, handAngSpeed, ctx, anchor0, minFloorY, clampedDt, worldScale, 0f);
                return;
            }

            int subSteps = Math.Clamp((int)MathF.Ceiling(clampedDt / PlagueWhipPhysicsPolicy.MaxSubStepDt), 1, PlagueWhipPhysicsPolicy.MaxSubSteps);
            float subDt = clampedDt / subSteps;

            WhipVec3 handleAxis = safeRot.Rotate(WhipVec3.Up).Normalized;
            if (handleAxis.LengthSquared <= 1e-6f) handleAxis = WhipVec3.Up;
            float lashDrive = PlagueWhipPhysicsPolicy.ComputeAttackLashDrive(state, relHandSpeed, handAngSpeed);

            for (int s = 0; s < subSteps; ++s)
            {
                float subT = (s + 1) / (float)subSteps;
                WhipVec3 subAnchor = WhipVec3.Lerp(_prevAnchor0, anchor0, subT);
                StepUnsheathedSubStep(rigPos, safeRot, subAnchor, handleAxis, lashDrive, state, heroVel, heroSpeedXZ, minFloorY, subDt, worldScale);
            }

            _prevRigPos = rigPos;
            _prevRigRot = safeRot;
            _prevAnchor0 = anchor0;
            ComputeOutputs(rigPos, safeRot, worldScale, resetTransport: false);
            RecordTelemetry(state, heroSpeedXZ, relHandSpeed, handAngSpeed, ctx, anchor0, minFloorY, clampedDt, worldScale, lashDrive);
        }

        private int CountGroundedNodes(float minFloorY, float worldScale)
        {
            float eps = 0.025f * worldScale;
            int count = 0;
            for (int i = 1; i < _nodeCount; ++i)
            {
                if (NodePos[i].Y <= minFloorY + eps)
                    ++count;
            }
            return count;
        }

        private void RecordTelemetry(
            WhipActionState state,
            float heroSpeedXZ,
            float relHandSpeed,
            float handAngSpeed,
            WhipMotionContext ctx,
            WhipVec3 anchor0,
            float minFloorY,
            float dt,
            float worldScale,
            float lashDrive)
        {
            WhipVec3 tip = TipWorldPos;
            float stepDelta = _hasPrevTip ? WhipVec3.Distance(tip, _prevTipPos) : 0f;
            float tipVelY = _hasPrevTip && dt > 1e-5f ? (tip.Y - _prevTipPos.Y) / dt : 0f;
            bool nonAttack = state is WhipActionState.Idle or WhipActionState.Walking or WhipActionState.Running;
            bool signFlipBounce = nonAttack && _hasPrevTip && _prevTipVelY < -0.45f && tipVelY > 0.45f;
            if (signFlipBounce)
                ++WalkBounceCount;
            bool spike = nonAttack && (stepDelta > 0.08f * worldScale || signFlipBounce);

            _prevTipPos = tip;
            _prevTipVelY = tipVelY;
            _hasPrevTip = true;

            LastTelemetry = new WhipTelemetryFrame(
                state,
                heroSpeedXZ,
                relHandSpeed,
                handAngSpeed,
                ctx.IsAttackActive,
                ctx.HasHeroPos ? ctx.HeroPos : _prevRigPos,
                anchor0,
                minFloorY,
                tip,
                tip.Y - minFloorY,
                stepDelta,
                tipVelY,
                CountGroundedNodes(minFloorY, worldScale),
                lashDrive,
                spike);
        }

        private void StepSheathed(WhipVec3 rigPos, WhipQuat rigRot, WhipVec3 anchor0, float dt, float worldScale, float minFloorY)
        {
            WhipQuat deltaRot = rigRot * WhipQuat.Inverse(_prevRigRot);
            float relax = 1f - MathF.Exp(-14.0f * dt);
            for (int i = 0; i < _nodeCount; ++i)
            {
                WhipVec3 rel = NodePos[i] - _prevRigPos;
                WhipVec3 transported = rigPos + deltaRot.Rotate(rel);
                WhipVec3 target = ComputeSheathedTarget(rigPos, rigRot, worldScale, i);
                WhipVec3 next = i == 0 ? anchor0 : WhipVec3.Lerp(transported, target, relax);
                NodePos[i] = next;
                _prevNodePos[i] = next;
            }
            SolveDistanceAndCapsule(rigPos, rigRot, anchor0, worldScale, applyGroundFloor: false, applyBendLimit: false, minFloorY);
        }

        private void StepUnsheathedSubStep(
            WhipVec3 rigPos,
            WhipQuat rigRot,
            WhipVec3 anchor0,
            WhipVec3 handleAxis,
            float lashDrive,
            WhipActionState state,
            WhipVec3 heroVel,
            float heroSpeedXZ,
            float minFloorY,
            float dt,
            float worldScale)
        {
            float dtSq = dt * dt;
            float gravScale = (1f - 0.50f * lashDrive) * worldScale;
            WhipVec3 grav = new(0f, PlagueWhipPhysicsPolicy.GravityY * gravScale, 0f);
            float lashAccelMag = lashDrive * 22.0f * worldScale;
            bool nonAttack = state != WhipActionState.Attacking;
            WhipVec3 trailDir = default;
            float trailMag = 0f;
            if (nonAttack && heroSpeedXZ >= 0.30f)
            {
                var dirXZ = new WhipVec3(-heroVel.X, 0f, -heroVel.Z).Normalized;
                if (dirXZ.LengthSquared > 1e-6f)
                {
                    trailDir = dirXZ;
                    trailMag = MathF.Min(heroSpeedXZ, 6.0f) * PlagueWhipPhysicsPolicy.WalkTrailDragScale * worldScale;
                }
            }

            NodePos[0] = anchor0;
            _prevNodePos[0] = anchor0;

            float maxDisp = 28.0f * worldScale * dt;
            float groundEps = 0.03f * worldScale;

            for (int i = 1; i < _nodeCount; ++i)
            {
                float t = i / (float)(_nodeCount - 1);
                float idleDamp = PlagueWhipPhysicsPolicy.IdleDampingRoot +
                                 (PlagueWhipPhysicsPolicy.IdleDampingTip - PlagueWhipPhysicsPolicy.IdleDampingRoot) * t;
                float lashDamp = PlagueWhipPhysicsPolicy.LashDampingRoot +
                                 (PlagueWhipPhysicsPolicy.LashDampingTip - PlagueWhipPhysicsPolicy.LashDampingRoot) * t;
                float damping = idleDamp + (lashDamp - idleDamp) * lashDrive;

                WhipVec3 vel = (NodePos[i] - _prevNodePos[i]) * damping;
                if (nonAttack && t > 0.20f && vel.Y > 0f)
                    vel = new WhipVec3(vel.X, vel.Y * PlagueWhipPhysicsPolicy.WalkUpwardVelDamp, vel.Z);

                float velLen = vel.Length;
                if (velLen > maxDisp && velLen > 1e-6f)
                    vel = vel * (maxDisp / velLen);
                _prevNodePos[i] = NodePos[i];

                WhipVec3 accel = grav + handleAxis * (lashAccelMag * (0.35f + 0.65f * t));
                if (trailMag > 0f && NodePos[i].Y > minFloorY + groundEps)
                    accel += trailDir * (trailMag * t);

                NodePos[i] = NodePos[i] + vel + accel * dtSq;
            }

            SolveDistanceAndCapsule(rigPos, rigRot, anchor0, worldScale, applyGroundFloor: true, applyBendLimit: !nonAttack, minFloorY);
            ApplyFloorAndIdleSettling(minFloorY, worldScale, lashDrive, dt);
        }

        private void ApplyFloorAndIdleSettling(float minFloorY, float worldScale, float lashDrive, float dt)
        {
            float floorEps = 1e-3f * worldScale;
            float sleepDist = PlagueWhipPhysicsPolicy.IdleSleepSpeedThreshold * worldScale * dt;

            for (int i = 1; i < _nodeCount; ++i)
            {
                if (NodePos[i].Y <= minFloorY + floorEps)
                {
                    var zeroYPrev = new WhipVec3(_prevNodePos[i].X, NodePos[i].Y, _prevNodePos[i].Z);
                    _prevNodePos[i] = WhipVec3.Lerp(zeroYPrev, NodePos[i], PlagueWhipPhysicsPolicy.FloorSettleBlend);
                }
                else if (lashDrive < 0.02f && WhipVec3.Distance(NodePos[i], _prevNodePos[i]) < sleepDist)
                {
                    _prevNodePos[i] = WhipVec3.Lerp(_prevNodePos[i], NodePos[i], PlagueWhipPhysicsPolicy.IdleSleepBlend);
                }
            }
        }

        private void ApplyStaticAnchorAndConstraints(
            WhipVec3 rigPos, WhipQuat rigRot, WhipVec3 anchor0, float worldScale, bool isSheathed, float minFloorY)
        {
            NodePos[0] = anchor0;
            _prevNodePos[0] = anchor0;
            SolveDistanceAndCapsule(rigPos, rigRot, anchor0, worldScale, applyGroundFloor: !isSheathed, applyBendLimit: !isSheathed, minFloorY);
        }

        private void SolveDistanceAndCapsule(
            WhipVec3 rigPos,
            WhipQuat rigRot,
            WhipVec3 anchor0,
            float worldScale,
            bool applyGroundFloor,
            bool applyBendLimit,
            float minFloorY)
        {
            WhipQuat invRigRot = WhipQuat.Inverse(rigRot);

            for (int iter = 0; iter < PlagueWhipPhysicsPolicy.ConstraintIterations; ++iter)
            {
                NodePos[0] = anchor0;

                for (int i = 0; i < _nodeCount - 1; ++i)
                {
                    float targetLen = _spec.SegmentLengths[i] * worldScale;
                    WhipVec3 delta = NodePos[i + 1] - NodePos[i];
                    float dist = delta.Length;
                    if (dist < 1e-6f)
                    {
                        delta = WhipVec3.Down * targetLen;
                        dist = targetLen;
                    }

                    float diff = (dist - targetLen) / dist;
                    if (i == 0)
                    {
                        NodePos[1] -= delta * diff;
                    }
                    else
                    {
                        const float wA = 0.35f;
                        const float wB = 0.65f;
                        NodePos[i] += delta * (diff * wA);
                        NodePos[i + 1] -= delta * (diff * wB);
                    }
                }

                if (applyBendLimit)
                {
                    float bendClearY = minFloorY + 0.05f * worldScale;
                    for (int i = 1; i < _nodeCount - 1; ++i)
                    {
                        // Ground reaction supports segments near or on the floor so bend stiffness never kicks a floor fold upward.
                        if (applyGroundFloor && (NodePos[i].Y <= bendClearY || NodePos[i + 1].Y <= bendClearY))
                            continue;

                        WhipVec3 prevDir = (NodePos[i] - NodePos[i - 1]).Normalized;
                        WhipVec3 nextVec = NodePos[i + 1] - NodePos[i];
                        float nextLen = nextVec.Length;
                        if (prevDir.LengthSquared <= 1e-6f || nextLen <= 1e-6f) continue;

                        WhipVec3 nextDir = nextVec / nextLen;
                        float dot = Math.Clamp(WhipVec3.Dot(prevDir, nextDir), -1f, 1f);
                        if (dot < _cosMaxBend)
                        {
                            float curAngle = MathF.Acos(dot);
                            float maxAngle = PlagueWhipPhysicsPolicy.MaxSegmentBendDeg * (MathF.PI / 180f);
                            WhipVec3 axis = WhipVec3.Cross(prevDir, nextDir).Normalized;
                            if (axis.LengthSquared <= 1e-6f)
                                axis = WhipVec3.Cross(prevDir, WhipVec3.Right).Normalized;
                            if (axis.LengthSquared <= 1e-6f)
                                axis = WhipVec3.Forward;

                            float fixAngle = (maxAngle - curAngle) * PlagueWhipPhysicsPolicy.AirBendRelaxation;
                            WhipVec3 clampedDir = WhipQuat.FromAxisAngle(axis, fixAngle).Rotate(nextDir).Normalized;
                            float targetLen = _spec.SegmentLengths[i] * worldScale;
                            WhipVec3 bent = NodePos[i] + clampedDir * targetLen;
                            if (applyGroundFloor && bent.Y < minFloorY)
                                bent = new WhipVec3(bent.X, minFloorY, bent.Z);
                            NodePos[i + 1] = bent;
                        }
                    }
                }

                // Handle capsule push-out so cord never passes through grip handle/wrist.
                float minY = PlagueWhipPhysicsPolicy.HandleCapsuleMinY * worldScale;
                float maxY = PlagueWhipPhysicsPolicy.HandleCapsuleMaxY * worldScale;
                float capR = PlagueWhipPhysicsPolicy.HandleCapsuleRadius * worldScale;
                for (int i = 2; i < _nodeCount; ++i)
                {
                    WhipVec3 local = invRigRot.Rotate(NodePos[i] - rigPos);
                    float clampedY = Math.Clamp(local.Y, minY, maxY);
                    WhipVec3 closest = new(0f, clampedY, 0f);
                    WhipVec3 radial = local - closest;
                    float dist = radial.Length;
                    if (dist < capR)
                    {
                        WhipVec3 pushDir = dist > 1e-5f ? radial / dist : WhipVec3.Forward;
                        WhipVec3 pushedLocal = closest + pushDir * capR;
                        NodePos[i] = rigPos + rigRot.Rotate(pushedLocal);
                    }
                }

                if (applyGroundFloor)
                {
                    for (int i = 1; i < _nodeCount; ++i)
                    {
                        if (NodePos[i].Y < minFloorY)
                        {
                            NodePos[i] = new WhipVec3(NodePos[i].X, minFloorY, NodePos[i].Z);
                            if (iter == PlagueWhipPhysicsPolicy.ConstraintIterations - 1)
                            {
                                // Subtle floor friction on ground-contact nodes.
                                float vx = (NodePos[i].X - _prevNodePos[i].X) * (1f - PlagueWhipPhysicsPolicy.GroundContactHorizontalDrag);
                                float vz = (NodePos[i].Z - _prevNodePos[i].Z) * (1f - PlagueWhipPhysicsPolicy.GroundContactHorizontalDrag);
                                _prevNodePos[i] = new WhipVec3(NodePos[i].X - vx, minFloorY, NodePos[i].Z - vz);
                            }
                        }
                    }
                }
            }

            EnforceExactLengths(rigRot, anchor0, worldScale, minFloorY, applyGroundFloor);
        }

        private void EnforceExactLengths(
            WhipQuat rigRot,
            WhipVec3 anchor0,
            float worldScale,
            float minFloorY,
            bool applyGroundFloor)
        {
            NodePos[0] = anchor0;
            WhipVec3 fallbackDir = rigRot.Rotate(WhipVec3.Forward).Normalized;
            if (fallbackDir.LengthSquared <= 1e-6f) fallbackDir = WhipVec3.Forward;

            for (int i = 0; i < _nodeCount - 1; ++i)
            {
                float targetLen = _spec.SegmentLengths[i] * worldScale;
                WhipVec3 segDir = (NodePos[i + 1] - NodePos[i]).Normalized;
                if (segDir.LengthSquared <= 1e-6f)
                    segDir = i == 0 ? WhipVec3.Down : (NodePos[i] - NodePos[i - 1]).Normalized;
                if (segDir.LengthSquared <= 1e-6f)
                    segDir = WhipVec3.Down;

                WhipVec3 cand = NodePos[i] + segDir * targetLen;
                if (applyGroundFloor && cand.Y < minFloorY)
                {
                    float dy = Math.Clamp(minFloorY - NodePos[i].Y, -targetLen, targetLen);
                    float horizLen = MathF.Sqrt(MathF.Max(0f, targetLen * targetLen - dy * dy));
                    WhipVec3 horiz = new(segDir.X, 0f, segDir.Z);
                    float hNorm = horiz.Length;
                    WhipVec3 horizDir = hNorm > 1e-5f ? horiz / hNorm : new WhipVec3(fallbackDir.X, 0f, fallbackDir.Z).Normalized;
                    if (horizDir.LengthSquared <= 1e-6f) horizDir = WhipVec3.Forward;
                    cand = new WhipVec3(
                        NodePos[i].X + horizDir.X * horizLen,
                        minFloorY,
                        NodePos[i].Z + horizDir.Z * horizLen);
                }

                NodePos[i + 1] = cand;
            }
        }

        private WhipVec3 ComputeSheathedTarget(WhipVec3 rigPos, WhipQuat rigRot, float worldScale, int nodeIndex)
        {
            if (nodeIndex == 0)
                return rigPos + rigRot.Rotate(_spec.RestPositions[0]) * worldScale;

            float t = nodeIndex / (float)(_nodeCount - 1);
            float angle = t * MathF.PI * 5.2f;
            float radius = (0.06f + 0.14f * MathF.Sin(t * MathF.PI)) * worldScale;
            float drop = (-0.05f - 0.34f * t) * worldScale;
            var localOffset = new WhipVec3(
                MathF.Cos(angle) * radius,
                drop,
                MathF.Sin(angle) * radius);
            return rigPos + rigRot.Rotate(localOffset);
        }

        private void ResetFrameOrientationCache(WhipQuat rigRot)
        {
            WhipVec3 restUp = rigRot.Rotate(WhipVec3.Up).Normalized;
            if (restUp.LengthSquared <= 1e-6f) restUp = WhipVec3.Up;
            for (int i = 0; i < PlagueWhipPhysicsPolicy.CordBoneCount; ++i)
            {
                _prevSegDir[i] = restUp;
                _prevSegRot[i] = (rigRot * _spec.RestRotations[i]).Normalized;
            }
        }

        private void ComputeOutputs(WhipVec3 rigPos, WhipQuat rigRot, float worldScale, bool resetTransport)
        {
            BoneWorldPos[PlagueWhipPhysicsPolicy.HandleBoneIndex] =
                rigPos + rigRot.Rotate(_spec.RestPositions[PlagueWhipPhysicsPolicy.HandleBoneIndex]) * worldScale;
            BoneWorldRot[PlagueWhipPhysicsPolicy.HandleBoneIndex] =
                (rigRot * _spec.RestRotations[PlagueWhipPhysicsPolicy.HandleBoneIndex]).Normalized;

            float maxTwistRad = PlagueWhipPhysicsPolicy.MaxTwistDegPerStep * (MathF.PI / 180f);
            for (int i = 0; i < PlagueWhipPhysicsPolicy.CordBoneCount; ++i)
            {
                BoneWorldPos[i] = NodePos[i];
                WhipVec3 segDir = (NodePos[i + 1] - NodePos[i]).Normalized;
                if (segDir.LengthSquared <= 1e-6f)
                    segDir = _prevSegDir[i].LengthSquared > 1e-6f ? _prevSegDir[i] : rigRot.Rotate(WhipVec3.Up).Normalized;

                WhipQuat transported;
                if (resetTransport)
                {
                    WhipVec3 baseDir = rigRot.Rotate(WhipVec3.Up).Normalized;
                    WhipQuat align = WhipQuat.FromToRotation(baseDir, segDir);
                    transported = (align * rigRot * _spec.RestRotations[i]).Normalized;
                }
                else
                {
                    WhipQuat delta = WhipQuat.FromToRotation(_prevSegDir[i], segDir);
                    transported = (delta * _prevSegRot[i]).Normalized;

                    // Gentle twist relaxation toward parent frame so long combat spins never accumulate torsion flip.
                    WhipQuat refRot = i == 0 ? rigRot : BoneWorldRot[i - 1];
                    WhipVec3 curRight = transported.Rotate(WhipVec3.Right);
                    WhipVec3 refRight = refRot.Rotate(WhipVec3.Right);
                    WhipVec3 curProj = (curRight - segDir * WhipVec3.Dot(curRight, segDir)).Normalized;
                    WhipVec3 refProj = (refRight - segDir * WhipVec3.Dot(refRight, segDir)).Normalized;
                    if (curProj.LengthSquared > 1e-5f && refProj.LengthSquared > 1e-5f)
                    {
                        float dot = Math.Clamp(WhipVec3.Dot(curProj, refProj), -1f, 1f);
                        float signedSin = WhipVec3.Dot(segDir, WhipVec3.Cross(curProj, refProj));
                        float twistErr = MathF.Atan2(signedSin, dot);
                        float twistStep = Math.Clamp(twistErr * PlagueWhipPhysicsPolicy.TwistFollowBlend, -maxTwistRad, maxTwistRad);
                        transported = (WhipQuat.FromAxisAngle(segDir, twistStep) * transported).Normalized;
                    }
                }

                _prevSegDir[i] = segDir;
                _prevSegRot[i] = transported;
                BoneWorldRot[i] = transported;
            }

            TipWorldPos = NodePos[_nodeCount - 1];
        }
    }
}
