using System;
using System.Collections.Generic;

namespace TestRoom
{
    internal enum TestZoneKind
    {
        CentralHub = 0,
        CombatArena = 1,
        Elevation = 2,
        Slopes = 3,
        Stealth = 4,
        CliffAndBridge = 5,
    }

    internal enum BoxMaterialRole
    {
        PlatformDeck = 0,
        ClimbLedge = 1,
        RampGentle = 2,
        RampSteep = 3,
        RampLimit = 4,
        StealthWall = 5,
        CorridorWall = 6,
        Pillar = 7,
        Bridge = 8,
        ElevatorGantry = 9,
        TrimFloor = 10,
        SafetyCatch = 11,
    }

    internal enum PressurePlateAction
    {
        SpawnNext = 0,
        CyclePreset = 1,
        ToggleWaveMode = 2,
        SpawnDummyTrio = 3,
        ClearAndRestore = 4,
        ToggleGodMode = 5,
        ToggleInfiniteFocusStamina = 6,
        CycleSlowMo = 7,
        ReturnToOrigin = 8,
    }

    internal readonly struct CubeFaceSpec
    {
        public (float X, float Y, float Z) Normal { get; }
        public (float X, float Y, float Z) P0 { get; }
        public (float X, float Y, float Z) P1 { get; }
        public (float X, float Y, float Z) P2 { get; }
        public (float X, float Y, float Z) P3 { get; }

        public CubeFaceSpec(
            (float X, float Y, float Z) normal,
            (float X, float Y, float Z) p0,
            (float X, float Y, float Z) p1,
            (float X, float Y, float Z) p2,
            (float X, float Y, float Z) p3)
        {
            Normal = normal;
            P0 = p0;
            P1 = p1;
            P2 = p2;
            P3 = p3;
        }
    }

    internal readonly struct GeometryBoxSpec
    {
        public string Id { get; }
        public string Label { get; }
        public TestZoneKind Zone { get; }
        public BoxMaterialRole MaterialRole { get; }
        public float Dx { get; }
        public float Dy { get; }
        public float Dz { get; }
        public float HalfX { get; }
        public float HalfY { get; }
        public float HalfZ { get; }
        public float PitchDeg { get; }
        public float YawDeg { get; }
        public float RollDeg { get; }
        public bool IsSolidCollider { get; }
        public float QuatX { get; }
        public float QuatY { get; }
        public float QuatZ { get; }
        public float QuatW { get; }
        public float WorldHalfX { get; }
        public float WorldHalfY { get; }
        public float WorldHalfZ { get; }

        public GeometryBoxSpec(
            string id,
            string label,
            TestZoneKind zone,
            BoxMaterialRole materialRole,
            float dx,
            float dy,
            float dz,
            float halfX,
            float halfY,
            float halfZ,
            float pitchDeg,
            float yawDeg,
            float rollDeg,
            bool isSolidCollider)
        {
            Id = id;
            Label = label;
            Zone = zone;
            MaterialRole = materialRole;
            Dx = dx;
            Dy = dy;
            Dz = dz;
            HalfX = halfX;
            HalfY = halfY;
            HalfZ = halfZ;
            PitchDeg = pitchDeg;
            YawDeg = yawDeg;
            RollDeg = rollDeg;
            IsSolidCollider = isSolidCollider;

            TestRoomLayout.ComputeZxyQuaternion(pitchDeg, yawDeg, rollDeg, out float qx, out float qy, out float qz, out float qw);
            QuatX = qx;
            QuatY = qy;
            QuatZ = qz;
            QuatW = qw;
            TestRoomLayout.ComputeRotatedWorldExtents(qx, qy, qz, qw, halfX, halfY, halfZ, out float wx, out float wy, out float wz);
            WorldHalfX = wx;
            WorldHalfY = wy;
            WorldHalfZ = wz;
        }
    }

    internal readonly struct PressurePlateSpec
    {
        public PressurePlateAction Action { get; }
        public string Id { get; }
        public string Label { get; }
        public float Dx { get; }
        public float Dy { get; }
        public float Dz { get; }
        public float HalfX { get; }
        public float HalfZ { get; }
        public float AccentR { get; }
        public float AccentG { get; }
        public float AccentB { get; }

        public PressurePlateSpec(
            PressurePlateAction action,
            string id,
            string label,
            float dx,
            float dy,
            float dz,
            float halfX,
            float halfZ,
            float r,
            float g,
            float b)
        {
            Action = action;
            Id = id;
            Label = label;
            Dx = dx;
            Dy = dy;
            Dz = dz;
            HalfX = halfX;
            HalfZ = halfZ;
            AccentR = r;
            AccentG = g;
            AccentB = b;
        }
    }

    internal readonly struct ElevatorLayoutSpec
    {
        public float DockDx { get; }
        public float DockDy { get; }
        public float DockDz { get; }
        public float PlatformHalfX { get; }
        public float PlatformHalfZ { get; }
        public float TopOffsetY { get; }
        public float GantryHalfSpanX { get; }
        public float GantryHeight { get; }

        public ElevatorLayoutSpec(
            float dockDx,
            float dockDy,
            float dockDz,
            float platformHalfX,
            float platformHalfZ,
            float topOffsetY,
            float gantryHalfSpanX,
            float gantryHeight)
        {
            DockDx = dockDx;
            DockDy = dockDy;
            DockDz = dockDz;
            PlatformHalfX = platformHalfX;
            PlatformHalfZ = platformHalfZ;
            TopOffsetY = topOffsetY;
            GantryHalfSpanX = gantryHalfSpanX;
            GantryHeight = gantryHeight;
        }
    }

    internal readonly struct ZoneDescriptor
    {
        public TestZoneKind Zone { get; }
        public string DisplayName { get; }
        public float CenterDx { get; }
        public float CenterDz { get; }
        public float RadiusMeters { get; }

        public ZoneDescriptor(TestZoneKind zone, string displayName, float centerDx, float centerDz, float radiusMeters)
        {
            Zone = zone;
            DisplayName = displayName;
            CenterDx = centerDx;
            CenterDz = centerDz;
            RadiusMeters = radiusMeters;
        }
    }

    internal readonly struct CliffRecoverySpec
    {
        public float ThresholdDropDy { get; }
        public float BridgeMinDx { get; }
        public float BridgeMaxDx { get; }
        public float BridgeMinDz { get; }
        public float BridgeMaxDz { get; }
        public float BridgeDeckDy { get; }
        public float RecoveryMinDx { get; }
        public float RecoveryMaxDx { get; }
        public float RecoveryMinDz { get; }
        public float RecoveryMaxDz { get; }
        public float SafeFallbackDx { get; }
        public float SafeFallbackDy { get; }
        public float SafeFallbackDz { get; }

        public CliffRecoverySpec(
            float thresholdDropDy,
            float bridgeMinDx,
            float bridgeMaxDx,
            float bridgeMinDz,
            float bridgeMaxDz,
            float bridgeDeckDy,
            float recoveryMinDx,
            float recoveryMaxDx,
            float recoveryMinDz,
            float recoveryMaxDz,
            float safeFallbackDx,
            float safeFallbackDy,
            float safeFallbackDz)
        {
            ThresholdDropDy = thresholdDropDy;
            BridgeMinDx = bridgeMinDx;
            BridgeMaxDx = bridgeMaxDx;
            BridgeMinDz = bridgeMinDz;
            BridgeMaxDz = bridgeMaxDz;
            BridgeDeckDy = bridgeDeckDy;
            RecoveryMinDx = recoveryMinDx;
            RecoveryMaxDx = recoveryMaxDx;
            RecoveryMinDz = recoveryMinDz;
            RecoveryMaxDz = recoveryMaxDz;
            SafeFallbackDx = safeFallbackDx;
            SafeFallbackDy = safeFallbackDy;
            SafeFallbackDz = safeFallbackDz;
        }
    }

    internal sealed class TestRoomLayoutPlan
    {
        public float LayoutScale { get; }
        public GeometryBoxSpec[] Boxes { get; }
        public PressurePlateSpec[] Plates { get; }
        public ElevatorLayoutSpec Elevator { get; }
        public CliffRecoverySpec CliffRecovery { get; }
        public ZoneDescriptor[] Zones { get; }
        public (float Dx, float Dy, float Dz)[] DummyTrioOffsets { get; }
        public float RulerCenterDx { get; }
        public float RulerCenterDy { get; }
        public float RulerCenterDz { get; }
        public float RulerHalfExtentMeters { get; }
        public float HubDx { get; }
        public float HubDy { get; }
        public float HubDz { get; }
        public float StealthWallWidthMeters { get; }
        public float CorridorClearWidthMeters { get; }

        public TestRoomLayoutPlan(
            float layoutScale,
            GeometryBoxSpec[] boxes,
            PressurePlateSpec[] plates,
            ElevatorLayoutSpec elevator,
            CliffRecoverySpec cliffRecovery,
            ZoneDescriptor[] zones,
            (float Dx, float Dy, float Dz)[] dummyTrioOffsets,
            float rulerCenterDx,
            float rulerCenterDy,
            float rulerCenterDz,
            float rulerHalfExtentMeters,
            float hubDx = 0f,
            float hubDy = 0.1f,
            float hubDz = 0f,
            float stealthWallWidthMeters = 6.5f,
            float corridorClearWidthMeters = 2.0f)
        {
            LayoutScale = layoutScale;
            Boxes = boxes;
            Plates = plates;
            Elevator = elevator;
            CliffRecovery = cliffRecovery;
            Zones = zones;
            DummyTrioOffsets = dummyTrioOffsets;
            RulerCenterDx = rulerCenterDx;
            RulerCenterDy = rulerCenterDy;
            RulerCenterDz = rulerCenterDz;
            RulerHalfExtentMeters = rulerHalfExtentMeters;
            HubDx = hubDx;
            HubDy = hubDy;
            HubDz = hubDz;
            StealthWallWidthMeters = stealthWallWidthMeters;
            CorridorClearWidthMeters = corridorClearWidthMeters;
        }
    }

    internal static class TestRoomLayout
    {
        public const float ChunkBoundaryMarginMeters = 2.0f;

        // Verified Unity clockwise / outward normal face winding for all 6 faces of a unit cube:
        // dot(cross(P1 - P0, P2 - P0), Normal) > 0 for every face (fixes P2-05 inverted side walls).
        public static readonly CubeFaceSpec[] UnitCubeFaces =
        {
            // +Y Top (looking down: clockwise -X,-Z -> -X,+Z -> +X,+Z -> +X,-Z)
            new CubeFaceSpec((0f, 1f, 0f), (-0.5f, 0.5f, -0.5f), (-0.5f, 0.5f, 0.5f), (0.5f, 0.5f, 0.5f), (0.5f, 0.5f, -0.5f)),
            // -Y Bottom
            new CubeFaceSpec((0f, -1f, 0f), (-0.5f, -0.5f, 0.5f), (-0.5f, -0.5f, -0.5f), (0.5f, -0.5f, -0.5f), (0.5f, -0.5f, 0.5f)),
            // +Z Front (looking from +Z toward origin: +X is left, -X is right)
            new CubeFaceSpec((0f, 0f, 1f), (0.5f, -0.5f, 0.5f), (0.5f, 0.5f, 0.5f), (-0.5f, 0.5f, 0.5f), (-0.5f, -0.5f, 0.5f)),
            // -Z Back (looking from -Z toward origin: -X is left, +X is right)
            new CubeFaceSpec((0f, 0f, -1f), (-0.5f, -0.5f, -0.5f), (-0.5f, 0.5f, -0.5f), (0.5f, 0.5f, -0.5f), (0.5f, -0.5f, -0.5f)),
            // +X Right (looking from +X toward origin: -Z is left, +Z is right)
            new CubeFaceSpec((1f, 0f, 0f), (0.5f, -0.5f, -0.5f), (0.5f, 0.5f, -0.5f), (0.5f, 0.5f, 0.5f), (0.5f, -0.5f, 0.5f)),
            // -X Left (looking from -X toward origin: +Z is left, -Z is right)
            new CubeFaceSpec((-1f, 0f, 0f), (-0.5f, -0.5f, 0.5f), (-0.5f, 0.5f, 0.5f), (-0.5f, 0.5f, -0.5f), (-0.5f, -0.5f, -0.5f)),
        };

        // Computes Unity/Quantum ZXY Euler quaternion and normalizes to unit length.
        public static void ComputeZxyQuaternion(
            float pitchDeg,
            float yawDeg,
            float rollDeg,
            out float qx,
            out float qy,
            out float qz,
            out float qw)
        {
            const float Deg2Rad = MathF.PI / 180f;
            float hx = pitchDeg * Deg2Rad * 0.5f;
            float hy = yawDeg * Deg2Rad * 0.5f;
            float hz = rollDeg * Deg2Rad * 0.5f;

            float sx = MathF.Sin(hx), cx = MathF.Cos(hx);
            float sy = MathF.Sin(hy), cy = MathF.Cos(hy);
            float sz = MathF.Sin(hz), cz = MathF.Cos(hz);

            // Unity / Quantum order: q = qY * qX * qZ
            float yxW = cy * cx;
            float yxX = cy * sx;
            float yxY = sy * cx;
            float yxZ = -sy * sx;

            float x = yxX * cz + yxY * sz;
            float y = yxY * cz - yxX * sz;
            float z = yxW * sz + yxZ * cz;
            float w = yxW * cz - yxZ * sz;

            float norm = MathF.Sqrt(x * x + y * y + z * z + w * w);
            if (norm < 1e-6f)
            {
                qx = 0f; qy = 0f; qz = 0f; qw = 1f;
                return;
            }
            float inv = 1f / norm;
            qx = x * inv;
            qy = y * inv;
            qz = z * inv;
            qw = w * inv;
        }

        public static void ComputeRotatedWorldExtents(
            float qx,
            float qy,
            float qz,
            float qw,
            float hx,
            float hy,
            float hz,
            out float worldHx,
            out float worldHy,
            out float worldHz)
        {
            float xx = qx * qx, yy = qy * qy, zz = qz * qz;
            float xy = qx * qy, xz = qx * qz, yz = qy * qz;
            float wx = qw * qx, wy = qw * qy, wz = qw * qz;

            float m00 = 1f - 2f * (yy + zz);
            float m01 = 2f * (xy - wz);
            float m02 = 2f * (xz + wy);

            float m10 = 2f * (xy + wz);
            float m11 = 1f - 2f * (xx + zz);
            float m12 = 2f * (yz - wx);

            float m20 = 2f * (xz - wy);
            float m21 = 2f * (yz + wx);
            float m22 = 1f - 2f * (xx + yy);

            worldHx = MathF.Abs(m00) * hx + MathF.Abs(m01) * hy + MathF.Abs(m02) * hz;
            worldHy = MathF.Abs(m10) * hx + MathF.Abs(m11) * hy + MathF.Abs(m12) * hz;
            worldHz = MathF.Abs(m20) * hx + MathF.Abs(m21) * hy + MathF.Abs(m22) * hz;
        }

        // Creates a ramp starting flush at (startDx, startDy, startDz) and climbing along local +Z rotated by yawDeg.
        public static GeometryBoxSpec CreateRampFromBase(
            string id,
            string label,
            TestZoneKind zone,
            BoxMaterialRole role,
            float startDx,
            float startDy,
            float startDz,
            float width,
            float horizontalLength,
            float thickness,
            float slopeDeg,
            float yawDeg,
            out float topEndDx,
            out float topEndDy,
            out float topEndDz)
        {
            const float Deg2Rad = MathF.PI / 180f;
            float pitchRad = slopeDeg * Deg2Rad;
            float cosP = MathF.Cos(pitchRad);
            float sinP = MathF.Sin(pitchRad);
            float slopeLength = horizontalLength / MathF.Max(0.25f, cosP);
            float halfX = width * 0.5f;
            float halfY = thickness * 0.5f;
            float halfZ = slopeLength * 0.5f;

            // Local center relative to top-surface start edge when facing +Z:
            float localDy = halfZ * sinP - halfY * cosP;
            float localDz = halfZ * cosP + halfY * sinP;

            // Rotate longitudinal offset by yawDeg around Y (+Z -> (sinY, cosY)):
            float yawRad = yawDeg * Deg2Rad;
            float sinY = MathF.Sin(yawRad);
            float cosY = MathF.Cos(yawRad);

            float centerDx = startDx + localDz * sinY;
            float centerDy = startDy + localDy;
            float centerDz = startDz + localDz * cosY;

            topEndDx = startDx + horizontalLength * sinY;
            topEndDy = startDy + horizontalLength * MathF.Tan(pitchRad);
            topEndDz = startDz + horizontalLength * cosY;

            return new GeometryBoxSpec(
                id, label, zone, role,
                centerDx, centerDy, centerDz,
                halfX, halfY, halfZ,
                pitchDeg: -slopeDeg, yawDeg: yawDeg, rollDeg: 0f,
                isSolidCollider: true);
        }

        public static TestRoomLayoutPlan BuildDefault(float scale = 1.0f)
        {
            float s = Math.Clamp(scale, 0.55f, 1.0f);
            var boxes = new List<GeometryBoxSpec>(40);

            // 1. Crucible Elevator Gantry (flanks permanent navigable dock pad)
            float dockDx = 0f;
            float dockDy = 0f;
            float dockDz = 9.5f * s;
            float gantrySpanX = 3.1f * s;
            float gantryHeight = 7.4f * s;

            boxes.Add(new GeometryBoxSpec(
                "elev_pillar_west", "升降梯立柱·西", TestZoneKind.CombatArena, BoxMaterialRole.ElevatorGantry,
                dockDx - gantrySpanX, gantryHeight * 0.5f, dockDz,
                0.35f, gantryHeight * 0.5f, 0.35f, 0f, 0f, 0f, isSolidCollider: true));
            boxes.Add(new GeometryBoxSpec(
                "elev_pillar_east", "升降梯立柱·东", TestZoneKind.CombatArena, BoxMaterialRole.ElevatorGantry,
                dockDx + gantrySpanX, gantryHeight * 0.5f, dockDz,
                0.35f, gantryHeight * 0.5f, 0.35f, 0f, 0f, 0f, isSolidCollider: true));
            boxes.Add(new GeometryBoxSpec(
                "elev_crossbeam", "升降梯顶梁", TestZoneKind.CombatArena, BoxMaterialRole.ElevatorGantry,
                dockDx, gantryHeight + 0.30f, dockDz,
                gantrySpanX + 0.5f, 0.30f, 0.45f, 0f, 0f, 0f, isSolidCollider: false));

            // 2. Elevation Zone (East wing: +0.8m step, +2.0m climbable ledge, +4.2m plunge deck + connected ramps)
            float eBaseX = 13.5f * s;
            boxes.Add(new GeometryBoxSpec(
                "elev_plat_08", "低台 +0.8m", TestZoneKind.Elevation, BoxMaterialRole.PlatformDeck,
                eBaseX, 0.40f, -2.8f * s,
                2.0f * s, 0.40f, 2.0f * s, 0f, 0f, 0f, isSolidCollider: true));

            // +2.0m climbable ledge & ramp with zero vertical lip at platform join (R2-P2-01, R3-P2-03)
            var rampTo20 = CreateRampFromBase(
                "elev_ramp_to_20", "高台接入坡道 (18°)", TestZoneKind.Elevation, BoxMaterialRole.RampGentle,
                eBaseX - 0.8f * s, 0f, -0.8f * s,
                1.8f * s, 6.15f * s, 0.35f, slopeDeg: 18f, yawDeg: 0f,
                out _, out float top20Y, out float top20Z);
            boxes.Add(rampTo20);
            float ledgeHalfY = top20Y * 0.5f;
            float plat20HalfZ = 2.2f * s;
            boxes.Add(new GeometryBoxSpec(
                "elev_plat_20", "攀爬台 (+2.0m)", TestZoneKind.Elevation, BoxMaterialRole.ClimbLedge,
                eBaseX + 0.2f * s, ledgeHalfY, top20Z + plat20HalfZ,
                2.4f * s, ledgeHalfY, plat20HalfZ, 0f, 0f, 0f, isSolidCollider: true));

            var rampTo42 = CreateRampFromBase(
                "elev_ramp_20_to_42", "高台二层斜坡 (22°)", TestZoneKind.Elevation, BoxMaterialRole.RampSteep,
                eBaseX + 0.4f * s, top20Y, top20Z + plat20HalfZ * 2f - 0.2f * s,
                1.8f * s, 5.4f * s, 0.35f, slopeDeg: 22f, yawDeg: 0f,
                out _, out float top42Y, out float top42Z);
            boxes.Add(rampTo42);
            float plungeHalfY = top42Y * 0.5f;
            float plat42HalfZ = 2.4f * s;
            boxes.Add(new GeometryBoxSpec(
                "elev_plat_42", "下落攻击高台", TestZoneKind.Elevation, BoxMaterialRole.PlatformDeck,
                eBaseX + 0.8f * s, plungeHalfY, top42Z + plat42HalfZ,
                2.4f * s, plungeHalfY, plat42HalfZ, 0f, 0f, 0f, isSolidCollider: true));

            // 3. Graduated Slope Track (West wing: 15°, 28°, 42° limit + wavy; platforms derive height from ramp tops)
            float wBaseX = -13.0f * s;
            var ramp15 = CreateRampFromBase(
                "slope_15", "15° 缓坡", TestZoneKind.Slopes, BoxMaterialRole.RampGentle,
                wBaseX, 0f, -2.5f * s,
                2.2f * s, 5.2f * s, 0.35f, slopeDeg: 15f, yawDeg: 0f,
                out _, out float r15TopY, out float r15TopZ);
            boxes.Add(ramp15);
            boxes.Add(new GeometryBoxSpec(
                "slope_15_top", "15° 坡顶平台", TestZoneKind.Slopes, BoxMaterialRole.PlatformDeck,
                wBaseX, r15TopY - 0.18f, r15TopZ + 1.2f * s,
                1.1f * s, 0.18f, 1.2f * s, 0f, 0f, 0f, isSolidCollider: true));

            var ramp28 = CreateRampFromBase(
                "slope_28", "28° 陡坡", TestZoneKind.Slopes, BoxMaterialRole.RampSteep,
                wBaseX - 3.2f * s, 0f, -2.5f * s,
                2.2f * s, 5.2f * s, 0.35f, slopeDeg: 28f, yawDeg: 0f,
                out _, out float r28TopY, out float r28TopZ);
            boxes.Add(ramp28);
            boxes.Add(new GeometryBoxSpec(
                "slope_28_top", "28° 坡顶平台", TestZoneKind.Slopes, BoxMaterialRole.PlatformDeck,
                wBaseX - 3.2f * s, r28TopY - 0.18f, r28TopZ + 1.2f * s,
                1.1f * s, 0.18f, 1.2f * s, 0f, 0f, 0f, isSolidCollider: true));

            var ramp42 = CreateRampFromBase(
                "slope_42_limit", "42° 极限坡度", TestZoneKind.Slopes, BoxMaterialRole.RampLimit,
                wBaseX - 6.4f * s, 0f, -2.5f * s,
                2.2f * s, 4.2f * s, 0.35f, slopeDeg: 42f, yawDeg: 0f,
                out _, out _, out _);
            boxes.Add(ramp42);

            // Wavy terrain strip seamlessly chained end-to-end
            var wavy1 = CreateRampFromBase(
                "slope_wavy_1", "起伏坡 A (+12°)", TestZoneKind.Slopes, BoxMaterialRole.RampGentle,
                wBaseX - 3.2f * s, 0f, 7.5f * s,
                2.4f * s, 2.4f * s, 0.30f, slopeDeg: 12f, yawDeg: 0f,
                out _, out float w1Y, out float w1Z);
            boxes.Add(wavy1);
            var wavy2 = CreateRampFromBase(
                "slope_wavy_2", "起伏坡 B (-12°)", TestZoneKind.Slopes, BoxMaterialRole.RampGentle,
                wBaseX - 3.2f * s, w1Y, w1Z,
                2.4f * s, 2.4f * s, 0.30f, slopeDeg: -12f, yawDeg: 0f,
                out _, out float w2Y, out float w2Z);
            boxes.Add(wavy2);
            var wavy3 = CreateRampFromBase(
                "slope_wavy_3", "起伏坡 C (+12°)", TestZoneKind.Slopes, BoxMaterialRole.RampGentle,
                wBaseX - 3.2f * s, w2Y, w2Z,
                2.4f * s, 2.4f * s, 0.30f, slopeDeg: 12f, yawDeg: 0f,
                out _, out _, out _);
            boxes.Add(wavy3);

            // 4. Stealth Wall / 90° Corner / 2m Corridor / 3x3 Pillars (preserve >=6.0m wall & 2.0m corridor calibration where geometry fits; R2-P2-02)
            float stealthHalfX = s >= 0.72f ? Math.Max(3.05f, 3.25f * s) : 3.25f * s;
            float corridorClear = s >= 0.72f ? 2.0f : 2.0f * s;
            boxes.Add(new GeometryBoxSpec(
                "stealth_wall_main", "贴墙潜行基准墙", TestZoneKind.Stealth, BoxMaterialRole.StealthWall,
                -7.2f * s, 1.40f, 19.5f * s,
                stealthHalfX, 1.40f, 0.35f, 0f, 0f, 0f, isSolidCollider: true));
            boxes.Add(new GeometryBoxSpec(
                "stealth_wall_corner", "90° 转角墙", TestZoneKind.Stealth, BoxMaterialRole.StealthWall,
                -7.2f * s - stealthHalfX - 0.35f, 1.40f, 17.6f * s,
                0.35f, 1.40f, 2.25f * s, 0f, 0f, 0f, isSolidCollider: true));
            boxes.Add(new GeometryBoxSpec(
                "stealth_wall_12", "潜行阈值墙 1.2m", TestZoneKind.Stealth, BoxMaterialRole.StealthWall,
                -1.6f * s, 0.60f, 19.5f * s,
                1.1f * s, 0.60f, 0.30f, 0f, 0f, 0f, isSolidCollider: true));
            boxes.Add(new GeometryBoxSpec(
                "stealth_wall_09", "潜行阈值墙 0.9m", TestZoneKind.Stealth, BoxMaterialRole.StealthWall,
                1.3f * s, 0.45f, 19.5f * s,
                1.0f * s, 0.45f, 0.30f, 0f, 0f, 0f, isSolidCollider: true));

            boxes.Add(new GeometryBoxSpec(
                "corridor_west", "2m 窄巷·西壁", TestZoneKind.Stealth, BoxMaterialRole.CorridorWall,
                4.2f * s, 1.30f, 18.8f * s,
                0.30f, 1.30f, 3.0f * s, 0f, 0f, 0f, isSolidCollider: true));
            boxes.Add(new GeometryBoxSpec(
                "corridor_east", "2m 窄巷·东壁", TestZoneKind.Stealth, BoxMaterialRole.CorridorWall,
                4.2f * s + 0.60f + corridorClear, 1.30f, 18.8f * s,
                0.30f, 1.30f, 3.0f * s, 0f, 0f, 0f, isSolidCollider: true));

            // 3x3 Stealth Pillar Matrix placed cleanly north-east of corridor & well north of elev_plat_42 (zero overlap; R3-P2-04)
            float pillarStartZ = Math.Max(22.2f * s, top42Z + plat42HalfZ * 2f + 1.8f);
            for (int px = 0; px < 3; px++)
            {
                for (int pz = 0; pz < 3; pz++)
                {
                    boxes.Add(new GeometryBoxSpec(
                        $"pillar_{px}_{pz}", "柱阵遮挡", TestZoneKind.Stealth, BoxMaterialRole.Pillar,
                        (10.0f + px * 2.6f) * s, 1.40f, pillarStartZ + pz * 2.5f * s,
                        0.32f, 1.40f, 0.32f, 0f, 0f, 0f, isSolidCollider: true));
                }
            }

            // 5. Cliff Edge + Narrow Bridge + Soft-Recovery Zone (South wing; Yaw=180 climbs toward -Z cleanly!)
            var bridgeRamp = CreateRampFromBase(
                "bridge_entry_ramp", "断崖桥引坡", TestZoneKind.CliffAndBridge, BoxMaterialRole.RampGentle,
                0f, 0f, -3.2f * s,
                2.0f * s, 4.2f * s, 0.30f, slopeDeg: 15f, yawDeg: 180f,
                out _, out float bridgeDeckDy, out float bridgeTopZ);
            boxes.Add(bridgeRamp);

            boxes.Add(new GeometryBoxSpec(
                "cliff_platform", "断崖观测台", TestZoneKind.CliffAndBridge, BoxMaterialRole.PlatformDeck,
                0f, bridgeDeckDy - 0.18f, bridgeTopZ - 1.5f * s,
                2.2f * s, 0.18f, 1.5f * s, 0f, 0f, 0f, isSolidCollider: true));

            boxes.Add(new GeometryBoxSpec(
                "narrow_bridge", "1.4m 独木窄桥", TestZoneKind.CliffAndBridge, BoxMaterialRole.Bridge,
                0f, bridgeDeckDy - 0.18f, bridgeTopZ - 6.0f * s,
                0.70f, 0.18f, 3.0f * s, 0f, 0f, 0f, isSolidCollider: true));

            boxes.Add(new GeometryBoxSpec(
                "cliff_safety_catch", "软回收兜底台", TestZoneKind.CliffAndBridge, BoxMaterialRole.SafetyCatch,
                0f, -2.50f, bridgeTopZ - 5.5f * s,
                6.0f * s, 0.25f, 5.5f * s, 0f, 0f, 0f, isSolidCollider: true));

            float pMainHalf = MathF.Min(0.82f, 0.82f * s);
            float pHalf = MathF.Min(0.75f, 0.72f * s);
            var plates = new[]
            {
                new PressurePlateSpec(PressurePlateAction.SpawnNext, "plate_spawn", "踩下：升降梯出怪",
                    0f, 0f, 3.4f * s, pMainHalf, pMainHalf, 0.95f, 0.68f, 0.22f),
                new PressurePlateSpec(PressurePlateAction.CyclePreset, "plate_preset", "切换怪物预设",
                    -3.2f * s, 0f, 3.2f * s, pHalf, pHalf, 0.32f, 0.78f, 0.95f),
                new PressurePlateSpec(PressurePlateAction.ToggleWaveMode, "plate_wave", "波次/自动补怪",
                    3.2f * s, 0f, 3.2f * s, pHalf, pHalf, 0.88f, 0.45f, 0.95f),
                new PressurePlateSpec(PressurePlateAction.SpawnDummyTrio, "plate_trio", "召唤3木桩三角阵",
                    -6.0f * s, 0f, 2.8f * s, pHalf, pHalf, 0.95f, 0.86f, 0.35f),
                new PressurePlateSpec(PressurePlateAction.ClearAndRestore, "plate_clear", "清场并回满状态",
                    6.0f * s, 0f, 2.8f * s, pHalf, pHalf, 0.35f, 0.92f, 0.58f),
                new PressurePlateSpec(PressurePlateAction.ToggleGodMode, "plate_god", "无敌开关",
                    -5.8f * s, 0f, -0.4f * s, pHalf, pHalf, 0.98f, 0.35f, 0.35f),
                new PressurePlateSpec(PressurePlateAction.ToggleInfiniteFocusStamina, "plate_focus", "无限专注/体力",
                    -2.9f * s, 0f, -0.4f * s, pHalf, pHalf, 0.35f, 0.65f, 1.00f),
                new PressurePlateSpec(PressurePlateAction.CycleSlowMo, "plate_slowmo", "慢动作倍率",
                    2.9f * s, 0f, -0.4f * s, pHalf, pHalf, 0.72f, 0.52f, 0.98f),
                new PressurePlateSpec(PressurePlateAction.ReturnToOrigin, "plate_return", "长按0.45s返回原处",
                    3.6f * s, 0f, -3.4f * s, pMainHalf, pMainHalf, 0.18f, 0.95f, 0.76f),
            };

            var elevator = new ElevatorLayoutSpec(
                dockDx: dockDx,
                dockDy: dockDy,
                dockDz: dockDz,
                platformHalfX: 2.15f * s,
                platformHalfZ: 2.15f * s,
                topOffsetY: gantryHeight - 0.6f,
                gantryHalfSpanX: gantrySpanX,
                gantryHeight: gantryHeight);

            var cliffRecovery = new CliffRecoverySpec(
                thresholdDropDy: -2.0f,
                bridgeMinDx: -2.4f * s,
                bridgeMaxDx: 2.4f * s,
                bridgeMinDz: bridgeTopZ - 9.0f * s,
                bridgeMaxDz: bridgeTopZ + 0.5f,
                bridgeDeckDy: bridgeDeckDy,
                recoveryMinDx: -14.0f * s,
                recoveryMaxDx: 14.0f * s,
                recoveryMinDz: bridgeTopZ - 14.0f * s,
                recoveryMaxDz: -2.0f * s,
                safeFallbackDx: 0f,
                safeFallbackDy: 0.1f,
                safeFallbackDz: 1.0f);

            var zones = new[]
            {
                new ZoneDescriptor(TestZoneKind.CentralHub, "控制台·石板区", 0f, 1.5f * s, 7.5f * s),
                new ZoneDescriptor(TestZoneKind.CombatArena, "升降梯战斗区·距离刻度场", dockDx, dockDz, 7.5f * s),
                new ZoneDescriptor(TestZoneKind.Elevation, "高低差平台·攀爬/下落区", eBaseX, 4.0f * s, 8.5f * s),
                new ZoneDescriptor(TestZoneKind.Slopes, "坡度测试道 (15°/28°/42°/起伏)", wBaseX - 3.0f * s, 4.0f * s, 8.5f * s),
                new ZoneDescriptor(TestZoneKind.Stealth, "潜行/转角/2m窄巷/柱阵区", 0f, 19.0f * s, 11.5f * s),
                new ZoneDescriptor(TestZoneKind.CliffAndBridge, "断崖与1.4m窄桥·软回收区", 0f, bridgeTopZ - 3.5f * s, 7.5f * s),
            };

            var dummyOffsets = new[]
            {
                (0f, 0f, dockDz + 1.5f * s),
                (-2.2f * s, 0f, dockDz + 4.8f * s),
                (2.2f * s, 0f, dockDz + 4.8f * s),
            };

            return new TestRoomLayoutPlan(
                layoutScale: s,
                boxes: boxes.ToArray(),
                plates: plates,
                elevator: elevator,
                cliffRecovery: cliffRecovery,
                zones: zones,
                dummyTrioOffsets: dummyOffsets,
                rulerCenterDx: dockDx,
                rulerCenterDy: dockDy,
                rulerCenterDz: dockDz,
                rulerHalfExtentMeters: 7.0f * s,
                hubDx: 0f,
                hubDy: 0.1f,
                hubDz: 0f,
                stealthWallWidthMeters: stealthHalfX * 2f,
                corridorClearWidthMeters: corridorClear);
        }

        public static bool FitsWithinChunkBounds(
            TestRoomLayoutPlan plan,
            HostChunkSpec chunk,
            float anchorX,
            float anchorY,
            float anchorZ,
            out string violation)
        {
            if (plan == null)
            {
                violation = "layout plan is null";
                return false;
            }

            float minAllowedX = chunk.MinX + ChunkBoundaryMarginMeters;
            float maxAllowedX = chunk.MaxX - ChunkBoundaryMarginMeters;
            float minAllowedY = chunk.MinY + 0.5f;
            float maxAllowedY = chunk.MaxY - 0.5f;
            float minAllowedZ = chunk.MinZ + ChunkBoundaryMarginMeters;
            float maxAllowedZ = chunk.MaxZ - ChunkBoundaryMarginMeters;

            for (int i = 0; i < plan.Boxes.Length; i++)
            {
                GeometryBoxSpec b = plan.Boxes[i];
                float cx = anchorX + b.Dx;
                float cy = anchorY + b.Dy;
                float cz = anchorZ + b.Dz;

                if (cx - b.WorldHalfX < minAllowedX || cx + b.WorldHalfX > maxAllowedX ||
                    cy - b.WorldHalfY < minAllowedY || cy + b.WorldHalfY > maxAllowedY ||
                    cz - b.WorldHalfZ < minAllowedZ || cz + b.WorldHalfZ > maxAllowedZ)
                {
                    violation = $"box '{b.Id}' exceeds chunk '{chunk.Id}' bounds";
                    return false;
                }
            }

            for (int i = 0; i < plan.Plates.Length; i++)
            {
                PressurePlateSpec p = plan.Plates[i];
                float px = anchorX + p.Dx;
                float py = anchorY + p.Dy;
                float pz = anchorZ + p.Dz;

                if (px - p.HalfX < minAllowedX || px + p.HalfX > maxAllowedX ||
                    py < minAllowedY || py + 1.0f > maxAllowedY ||
                    pz - p.HalfZ < minAllowedZ || pz + p.HalfZ > maxAllowedZ)
                {
                    violation = $"plate '{p.Id}' exceeds chunk '{chunk.Id}' bounds";
                    return false;
                }
            }

            violation = null;
            return true;
        }

        // Fail-closed layout construction for any host chunk & anchor (returns false instead of building out-of-bounds geometry).
        public static bool TryBuildForHost(
            HostChunkSpec chunk,
            float anchorX,
            float anchorY,
            float anchorZ,
            out TestRoomLayoutPlan plan,
            out string failureReason)
        {
            float[] scales = { 1.0f, 0.85f, 0.72f };
            int[] yawSteps = { 0, 180, 90, 270 };
            for (int si = 0; si < scales.Length; si++)
            {
                var basePlan = BuildDefault(scales[si]);
                for (int yi = 0; yi < yawSteps.Length; yi++)
                {
                    var rotated = yawSteps[yi] == 0 ? basePlan : RotatePlanYawSteps(basePlan, yawSteps[yi]);
                    if (FitsWithinChunkBounds(rotated, chunk, anchorX, anchorY, anchorZ, out _))
                    {
                        plan = rotated;
                        failureReason = null;
                        return true;
                    }
                }
            }

            float chunkCenterX = (chunk.MinX + chunk.MaxX) * 0.5f;
            float chunkCenterZ = (chunk.MinZ + chunk.MaxZ) * 0.5f;
            float shiftX = Math.Clamp(chunkCenterX - anchorX, -14f, 14f);
            float shiftZ = Math.Clamp(chunkCenterZ - anchorZ, -18f, 18f);

            string lastViolation = "layout does not fit host chunk";
            foreach (float scale in new[] { 0.85f, 0.72f, 0.58f })
            {
                var shifted = ShiftPlanOffset(BuildDefault(scale), shiftX, shiftZ);
                if (FitsWithinChunkBounds(shifted, chunk, anchorX, anchorY, anchorZ, out lastViolation))
                {
                    plan = shifted;
                    failureReason = null;
                    return true;
                }
            }

            plan = null;
            failureReason = lastViolation;
            return false;
        }

        public static TestRoomLayoutPlan RotatePlanYawSteps(TestRoomLayoutPlan src, int yawDeg)
        {
            void Rot(float x, float z, out float rx, out float rz)
            {
                switch (yawDeg)
                {
                    case 90:  rx = z;  rz = -x; break;
                    case 180: rx = -x; rz = -z; break;
                    case 270: rx = -z; rz = x;  break;
                    default:  rx = x;  rz = z;  break;
                }
            }

            void RotBounds(float minX, float maxX, float minZ, float maxZ, out float outMinX, out float outMaxX, out float outMinZ, out float outMaxZ)
            {
                outMinX = float.MaxValue; outMaxX = float.MinValue;
                outMinZ = float.MaxValue; outMaxZ = float.MinValue;
                float[] xs = { minX, maxX };
                float[] zs = { minZ, maxZ };
                for (int ix = 0; ix < 2; ix++)
                    for (int iz = 0; iz < 2; iz++)
                    {
                        Rot(xs[ix], zs[iz], out float rbx, out float rbz);
                        outMinX = Math.Min(outMinX, rbx);
                        outMaxX = Math.Max(outMaxX, rbx);
                        outMinZ = Math.Min(outMinZ, rbz);
                        outMaxZ = Math.Max(outMaxZ, rbz);
                    }
            }

            var rotBoxes = new GeometryBoxSpec[src.Boxes.Length];
            for (int i = 0; i < src.Boxes.Length; i++)
            {
                var b = src.Boxes[i];
                Rot(b.Dx, b.Dz, out float rx, out float rz);
                rotBoxes[i] = new GeometryBoxSpec(
                    b.Id, b.Label, b.Zone, b.MaterialRole,
                    rx, b.Dy, rz,
                    b.HalfX, b.HalfY, b.HalfZ,
                    b.PitchDeg, (b.YawDeg + yawDeg) % 360f, b.RollDeg,
                    b.IsSolidCollider);
            }

            var rotPlates = new PressurePlateSpec[src.Plates.Length];
            for (int i = 0; i < src.Plates.Length; i++)
            {
                var p = src.Plates[i];
                Rot(p.Dx, p.Dz, out float rx, out float rz);
                float hx = (yawDeg == 90 || yawDeg == 270) ? p.HalfZ : p.HalfX;
                float hz = (yawDeg == 90 || yawDeg == 270) ? p.HalfX : p.HalfZ;
                rotPlates[i] = new PressurePlateSpec(
                    p.Action, p.Id, p.Label,
                    rx, p.Dy, rz,
                    hx, hz,
                    p.AccentR, p.AccentG, p.AccentB);
            }

            Rot(src.Elevator.DockDx, src.Elevator.DockDz, out float edX, out float edZ);
            var rotElev = new ElevatorLayoutSpec(
                edX, src.Elevator.DockDy, edZ,
                (yawDeg == 90 || yawDeg == 270) ? src.Elevator.PlatformHalfZ : src.Elevator.PlatformHalfX,
                (yawDeg == 90 || yawDeg == 270) ? src.Elevator.PlatformHalfX : src.Elevator.PlatformHalfZ,
                src.Elevator.TopOffsetY,
                src.Elevator.GantryHalfSpanX,
                src.Elevator.GantryHeight);

            RotBounds(src.CliffRecovery.BridgeMinDx, src.CliffRecovery.BridgeMaxDx,
                src.CliffRecovery.BridgeMinDz, src.CliffRecovery.BridgeMaxDz,
                out float minBx, out float maxBx, out float minBz, out float maxBz);
            RotBounds(src.CliffRecovery.RecoveryMinDx, src.CliffRecovery.RecoveryMaxDx,
                src.CliffRecovery.RecoveryMinDz, src.CliffRecovery.RecoveryMaxDz,
                out float minRx, out float maxRx, out float minRz, out float maxRz);
            Rot(src.CliffRecovery.SafeFallbackDx, src.CliffRecovery.SafeFallbackDz, out float fbX, out float fbZ);

            var rotCliff = new CliffRecoverySpec(
                src.CliffRecovery.ThresholdDropDy,
                minBx, maxBx, minBz, maxBz,
                src.CliffRecovery.BridgeDeckDy,
                minRx, maxRx, minRz, maxRz,
                fbX, src.CliffRecovery.SafeFallbackDy, fbZ);

            var rotZones = new ZoneDescriptor[src.Zones.Length];
            for (int i = 0; i < src.Zones.Length; i++)
            {
                var z = src.Zones[i];
                Rot(z.CenterDx, z.CenterDz, out float zx, out float zz);
                rotZones[i] = new ZoneDescriptor(z.Zone, z.DisplayName, zx, zz, z.RadiusMeters);
            }

            var rotDummies = new (float Dx, float Dy, float Dz)[src.DummyTrioOffsets.Length];
            for (int i = 0; i < src.DummyTrioOffsets.Length; i++)
            {
                var d = src.DummyTrioOffsets[i];
                Rot(d.Dx, d.Dz, out float ddx, out float ddz);
                rotDummies[i] = (ddx, d.Dy, ddz);
            }

            Rot(src.RulerCenterDx, src.RulerCenterDz, out float rcx, out float rcz);
            Rot(src.HubDx, src.HubDz, out float hdx, out float hdz);
            return new TestRoomLayoutPlan(
                src.LayoutScale,
                rotBoxes,
                rotPlates,
                rotElev,
                rotCliff,
                rotZones,
                rotDummies,
                rcx, src.RulerCenterDy, rcz,
                src.RulerHalfExtentMeters,
                hdx, src.HubDy, hdz,
                src.StealthWallWidthMeters,
                src.CorridorClearWidthMeters);
        }

        public static TestRoomLayoutPlan ShiftPlanOffset(TestRoomLayoutPlan src, float shiftX, float shiftZ)
        {
            if (MathF.Abs(shiftX) < 1e-4f && MathF.Abs(shiftZ) < 1e-4f)
                return src;

            var boxes = new GeometryBoxSpec[src.Boxes.Length];
            for (int i = 0; i < src.Boxes.Length; i++)
            {
                var b = src.Boxes[i];
                boxes[i] = new GeometryBoxSpec(
                    b.Id, b.Label, b.Zone, b.MaterialRole,
                    b.Dx + shiftX, b.Dy, b.Dz + shiftZ,
                    b.HalfX, b.HalfY, b.HalfZ,
                    b.PitchDeg, b.YawDeg, b.RollDeg,
                    b.IsSolidCollider);
            }

            var plates = new PressurePlateSpec[src.Plates.Length];
            for (int i = 0; i < src.Plates.Length; i++)
            {
                var p = src.Plates[i];
                plates[i] = new PressurePlateSpec(
                    p.Action, p.Id, p.Label,
                    p.Dx + shiftX, p.Dy, p.Dz + shiftZ,
                    p.HalfX, p.HalfZ,
                    p.AccentR, p.AccentG, p.AccentB);
            }

            var elev = new ElevatorLayoutSpec(
                src.Elevator.DockDx + shiftX, src.Elevator.DockDy, src.Elevator.DockDz + shiftZ,
                src.Elevator.PlatformHalfX, src.Elevator.PlatformHalfZ,
                src.Elevator.TopOffsetY, src.Elevator.GantryHalfSpanX, src.Elevator.GantryHeight);

            var cliff = new CliffRecoverySpec(
                src.CliffRecovery.ThresholdDropDy,
                src.CliffRecovery.BridgeMinDx + shiftX, src.CliffRecovery.BridgeMaxDx + shiftX,
                src.CliffRecovery.BridgeMinDz + shiftZ, src.CliffRecovery.BridgeMaxDz + shiftZ,
                src.CliffRecovery.BridgeDeckDy,
                src.CliffRecovery.RecoveryMinDx + shiftX, src.CliffRecovery.RecoveryMaxDx + shiftX,
                src.CliffRecovery.RecoveryMinDz + shiftZ, src.CliffRecovery.RecoveryMaxDz + shiftZ,
                src.CliffRecovery.SafeFallbackDx + shiftX, src.CliffRecovery.SafeFallbackDy, src.CliffRecovery.SafeFallbackDz + shiftZ);

            var zones = new ZoneDescriptor[src.Zones.Length];
            for (int i = 0; i < src.Zones.Length; i++)
            {
                var z = src.Zones[i];
                zones[i] = new ZoneDescriptor(z.Zone, z.DisplayName, z.CenterDx + shiftX, z.CenterDz + shiftZ, z.RadiusMeters);
            }

            var dummies = new (float Dx, float Dy, float Dz)[src.DummyTrioOffsets.Length];
            for (int i = 0; i < src.DummyTrioOffsets.Length; i++)
            {
                var d = src.DummyTrioOffsets[i];
                dummies[i] = (d.Dx + shiftX, d.Dy, d.Dz + shiftZ);
            }

            return new TestRoomLayoutPlan(
                src.LayoutScale,
                boxes,
                plates,
                elev,
                cliff,
                zones,
                dummies,
                src.RulerCenterDx + shiftX, src.RulerCenterDy, src.RulerCenterDz + shiftZ,
                src.RulerHalfExtentMeters,
                src.HubDx + shiftX, src.HubDy, src.HubDz + shiftZ,
                src.StealthWallWidthMeters,
                src.CorridorClearWidthMeters);
        }

        public static string ClassifyZoneName(TestRoomLayoutPlan plan, float relDx, float relDz)
        {
            if (plan == null || plan.Zones == null || plan.Zones.Length == 0)
                return "测试场地";

            string bestName = "测试场地";
            float bestDistSq = float.MaxValue;

            for (int i = 0; i < plan.Zones.Length; i++)
            {
                ZoneDescriptor z = plan.Zones[i];
                float dx = relDx - z.CenterDx;
                float dz = relDz - z.CenterDz;
                float distSq = dx * dx + dz * dz;
                if (distSq <= z.RadiusMeters * z.RadiusMeters && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestName = z.DisplayName;
                }
            }

            return bestName;
        }
    }
}
