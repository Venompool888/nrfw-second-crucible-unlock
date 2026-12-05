using System;
using System.Collections.Generic;

namespace NRFWWeapons
{
    internal enum DualThrowRegistrationDecision
    {
        Fail = 0,
        Add = 1,
        Reuse = 2,
    }

    internal readonly struct EulerDelta
    {
        internal readonly float PitchX;
        internal readonly float YawY;
        internal readonly float RollZ;

        internal EulerDelta(float pitchX, float yawY, float rollZ)
        {
            PitchX = pitchX;
            YawY = yawY;
            RollZ = rollZ;
        }

        internal static EulerDelta Zero => new(0f, 0f, 0f);

        internal static EulerDelta Lerp(EulerDelta a, EulerDelta b, float t) =>
            new(
                a.PitchX + (b.PitchX - a.PitchX) * t,
                a.YawY + (b.YawY - a.YawY) * t,
                a.RollZ + (b.RollZ - a.RollZ) * t);

        internal EulerDelta Scale(float s) => new(PitchX * s, YawY * s, RollZ * s);

        internal EulerDelta Add(EulerDelta other) =>
            new(PitchX + other.PitchX, YawY + other.YawY, RollZ + other.RollZ);
    }

    internal readonly struct DualThrowChoreographyPose
    {
        internal readonly float BlendWeight;
        internal readonly float HandGlowIntensity;
        internal readonly EulerDelta Spine2;
        internal readonly EulerDelta Spine3;
        internal readonly EulerDelta Spine4;
        internal readonly EulerDelta LeftShoulder;
        internal readonly EulerDelta LeftUpperArm;
        internal readonly EulerDelta LeftForearm;
        internal readonly EulerDelta LeftHand;
        internal readonly EulerDelta RightShoulder;
        internal readonly EulerDelta RightUpperArm;
        internal readonly EulerDelta RightForearm;
        internal readonly EulerDelta RightHand;

        internal DualThrowChoreographyPose(
            float blendWeight,
            float handGlowIntensity,
            EulerDelta spine2,
            EulerDelta spine3,
            EulerDelta spine4,
            EulerDelta leftShoulder,
            EulerDelta leftUpperArm,
            EulerDelta leftForearm,
            EulerDelta leftHand,
            EulerDelta rightShoulder,
            EulerDelta rightUpperArm,
            EulerDelta rightForearm,
            EulerDelta rightHand)
        {
            BlendWeight = blendWeight;
            HandGlowIntensity = handGlowIntensity;
            Spine2 = spine2;
            Spine3 = spine3;
            Spine4 = spine4;
            LeftShoulder = leftShoulder;
            LeftUpperArm = leftUpperArm;
            LeftForearm = leftForearm;
            LeftHand = leftHand;
            RightShoulder = rightShoulder;
            RightUpperArm = rightUpperArm;
            RightForearm = rightForearm;
            RightHand = rightHand;
        }
    }

    internal sealed class FlyingNunchuckPoseOutput
    {
        internal ChainQuat SpinFrameRot = ChainQuat.Identity;
        internal ChainVec3 GripLocalPos;
        internal ChainQuat GripLocalRot = ChainQuat.Identity;
        internal ChainVec3 FarLocalPos;
        internal ChainQuat FarLocalRot = ChainQuat.Identity;
        internal readonly ChainVec3[] LinkLocalPos;
        internal readonly ChainQuat[] LinkLocalRot;
        internal ChainVec3 TipALocalPos;
        internal ChainVec3 TipBLocalPos;
        internal float HalfSpreadAngleDeg;

        internal FlyingNunchuckPoseOutput(int linkCount)
        {
            int safeCount = Math.Max(0, linkCount);
            LinkLocalPos = new ChainVec3[safeCount];
            LinkLocalRot = new ChainQuat[safeCount];
            for (int i = 0; i < safeCount; ++i)
                LinkLocalRot[i] = ChainQuat.Identity;
        }
    }

    internal readonly struct RibbonSamplePoint
    {
        internal readonly ChainVec3 Center;
        internal readonly ChainVec3 WidthAxis;
        internal readonly float TimeSec;

        internal RibbonSamplePoint(ChainVec3 center, ChainVec3 widthAxis, float timeSec)
        {
            Center = center;
            WidthAxis = widthAxis;
            TimeSec = timeSec;
        }
    }

    internal sealed class FireRibbonGeometryData
    {
        internal ChainVec3[] Vertices = Array.Empty<ChainVec3>();
        internal ChainVec2[] UVs = Array.Empty<ChainVec2>();
        internal ChainColor32[] Colors = Array.Empty<ChainColor32>();
        internal int[] Triangles = Array.Empty<int>();
        internal int ActiveVertexCount;
        internal int ActiveIndexCount;
    }

    internal sealed class FireRibbonTrailRing
    {
        private readonly RibbonSamplePoint[] _samples;
        private int _head;
        private int _count;

        internal int Capacity => _samples.Length;
        internal int Count => _count;

        internal FireRibbonTrailRing(int capacity = NunchakuDualThrowPolicy.DefaultRibbonMaxSamples)
        {
            int cap = Math.Clamp(capacity, 4, 64);
            _samples = new RibbonSamplePoint[cap];
        }

        internal void Clear()
        {
            _head = 0;
            _count = 0;
        }

        internal void PushSample(ChainVec3 worldPos, ChainVec3 widthAxis, float timeSec, float minDistance = 0.035f)
        {
            if (!worldPos.IsFinite || !float.IsFinite(timeSec))
                return;

            ChainVec3 safeAxis = widthAxis.IsFinite && widthAxis.LengthSquared > 1e-6f
                ? widthAxis.Normalized
                : ChainVec3.Up;

            if (_count > 0)
            {
                int newestIdx = (_head + _count - 1) % _samples.Length;
                var newest = _samples[newestIdx];
                float distSq = (worldPos - newest.Center).LengthSquared;
                if (distSq < minDistance * minDistance)
                {
                    // Update newest point smoothly in place so stationary/micro-dt frames don't collapse triangles.
                    _samples[newestIdx] = new RibbonSamplePoint(worldPos, safeAxis, timeSec);
                    return;
                }
            }

            if (_count < _samples.Length)
            {
                int writeIdx = (_head + _count) % _samples.Length;
                _samples[writeIdx] = new RibbonSamplePoint(worldPos, safeAxis, timeSec);
                ++_count;
            }
            else
            {
                _samples[_head] = new RibbonSamplePoint(worldPos, safeAxis, timeSec);
                _head = (_head + 1) % _samples.Length;
            }
        }

        internal int CopyActiveNewestFirst(Span<RibbonSamplePoint> dst, float currentTimeSec, float maxLifetimeSec)
        {
            int written = 0;
            for (int i = _count - 1; i >= 0 && written < dst.Length; --i)
            {
                var s = _samples[(_head + i) % _samples.Length];
                if (currentTimeSec - s.TimeSec > maxLifetimeSec)
                    break;
                dst[written++] = s;
            }
            return written;
        }
    }

    /// <summary>
    /// Pure-managed constants, GUIDs, twin crossing boomerang kinematics, C1 dual-arm martial choreography,
    /// centrifugal 9-link flying nunchuck pose solver, and blazing fire-ribbon mesh generator for T-133.
    /// Zero Unity/IL2CPP dependencies so offline tests and PE audits compile this file directly.
    /// </summary>
    internal static class NunchakuDualThrowPolicy
    {
        internal const string RuneKey = "nunchaku_fire_throw";
        internal const string RuneIconResourceName = "NRFWWeapons.Icons.nunchaku_fire_throw.png";
        internal const string RuneNameZh = "烈火双掷";
        internal const string RuneNameEn = "Blazing Twin-Throw";
        internal const string RuneDescZh = "将左右双节棍裹挟烈焰双双甩出，化作两道交叉回旋的风火双轮穿透并点燃沿途敌群，随后凌空接回双掌。";
        internal const string RuneDescEn = "Hurl both blazing nunchaku in crossing boomerang arcs that pierce and ignite foes along twin paths before returning to both hands.";

        // Disjoint DynamicExplicit subspace inside T-049's 0x54303439 range (0x0200..0x020F).
        internal const ulong RuneGuidSubspace = 0x0000543034390200UL;
        internal const long RuneItemGuid = unchecked((long)((RuneGuidSubspace + 1UL) | 0xC000000000000000UL));
        internal const long RuneItemDataGuid = unchecked((long)((RuneGuidSubspace + 2UL) | 0x8000000000000000UL));
        internal const long RuneActionGuid = unchecked((long)((RuneGuidSubspace + 3UL) | 0xC000000000000000UL));
        internal const long RightProjectileGuid = unchecked((long)((RuneGuidSubspace + 4UL) | 0xC000000000000000UL));
        internal const long LeftProjectileGuid = unchecked((long)((RuneGuidSubspace + 5UL) | 0xC000000000000000UL));

        // Verified shipped templates in public build 22928553.
        internal const long TemplateFireThrowRuneGuid = 4487192392230842766L;     // fireThrow HeroRuneData
        internal const long TemplateFireThrowActionGuid = 2878512294756499723L;   // fireThrow MeleeAttackData
        internal const long BaseMartialBodyAnimGuid = 2985927564455780103L;       // specialNunchakuDoubleStrike.qanim
        internal const long ThrowAxeProjectileTemplateGuid = 986322588293530617L; // throwAxeThrowableData
        internal const long ThrowAxeViewDataGuid = 972739289946953892L;           // throwAxeThrowableViewData
        internal const long TomeOfHealingGuid = 2786631676086600159L;             // LocalizedMessage donor fallback

        // Native enum & fixed-point constants (verified against Il2Cppmoon.quantum.forsaken.dll).
        internal const long RawFpOne = 65536L;
        internal const int TargetFps = 60;
        internal const int DamageSchoolHeat = 4;
        internal const int DamageVisualTypeFire = 10;
        internal const int ProjectileModeLinear = 1;
        internal const int ProjectileResponsePierce = 1;
        internal const int ProjectileResponseStop = 0;
        internal const int CurveIdRotateToTargetMultiplier = 3;

        // Rune item & focus cost tuning.
        internal const int RuneDropLevel = 4;
        internal const int RuneBaseItemValue = 220;
        internal const long FocusCostRaw = 50L * RawFpOne; // 50 Focus (matches shipped Fire Throw)

        // Action timeline frame specification (108 frames = 1.800s @ 60fps).
        internal const int TotalFrames = 108;
        internal const int StartupFrames = 19;
        internal const int ActiveFrames = 63;
        internal const int RecoveryFrames = 26;
        internal const int WindupGuardStartFrame = 9;
        internal const int WindupGuardEndFrame = 19;
        internal const int RightReleaseFrame = 20; // 0.333s
        internal const int LeftReleaseFrame = 22;  // 0.367s
        internal const int QueueWindowFrame = 48;  // 0.800s
        internal const int InterruptActionFrame = 68; // 1.133s
        internal const int InterruptMoveFrame = 74;   // 1.233s
        internal const int InterruptAllFrame = 82;    // 1.367s
        internal const double TotalDurationSeconds = TotalFrames / (double)TargetFps;

        // Twin crossing boomerang flight tuning.
        internal const double OutboundInitialSpeed = 21.5;
        internal const double OutboundApexForwardSpeed = 5.8;
        internal const double LateralSweepOutSpeed = 5.4;
        internal const double LateralCrossCenterSpeed = 6.6;
        internal const double ReturnStartSpeed = 13.5;
        internal const double ReturnMaxSpeed = 25.0;
        internal const double TurnStartSeconds = 0.35;
        internal const double OutboundTurnSeconds = 0.45;
        internal const double TurnEndSeconds = 0.57;
        internal const double MaxFlightSeconds = 1.75;
        internal const double ProjectileLifetimeSeconds = 2.15;
        internal const double CatchRadius = 1.32;
        internal const double HandSocketLateralOffset = 0.26;
        internal const double HandSocketHeightOffset = 1.04;

        // Per-hit projectile damage scaling (each stick can hit outbound + return = up to 4 hits in the twin cross-zone).
        internal const double PerHitCompoundingModifier = -0.22; // 0.78x per hit * 4 max hits = ~3.12x full twin combo
        internal const double PerHitBasePoiseOffset = 1.5;
        internal const double PerHitKickbackMulti = 0.75;

        // Flying nunchuck visual spin & fire-ribbon parameters.
        internal const float FlyingSpinDegPerSec = 1160.0f;
        internal const float FlyingBankTiltDeg = 16.0f;
        internal const float StraightHalfSpreadDeg = 75.0f; // 150° centrifugal V-angle during fast flight
        internal const float ApexTurnHalfSpreadDeg = 52.0f; // 104° dynamic chain whip-bend at apex turnaround
        internal const int DefaultRibbonMaxSamples = 22;
        internal const float DefaultRibbonLifetimeSec = 0.24f;
        internal const float DefaultRibbonHeadHalfWidth = 0.135f;
        internal const float DefaultRibbonTailHalfWidth = 0.018f;

        // Eleanor's rune shop restock tables & activities (public build 22928553; L2/L3 inherit L1).
        internal static readonly (string Label, long TableGuid)[] EleanorStockTables =
        {
            ("L1", 2158456436930729744L),
            ("L4", 1333443564544948874L),
            ("L5", 114373307671387212L),
            ("L6", 3395828812775541147L),
        };

        internal static readonly (string Label, long ActivityGuid)[] EleanorRestockActivities =
        {
            ("L1", 1844235280710717142L),
            ("L2", 2798529980391566206L),
            ("L3", 2088651621857980134L),
            ("L4", 529959757935818788L),
            ("L5", 3300441053311872935L),
            ("L6", 2603510368564507464L),
        };

        internal static readonly long[] AllManagedGuids =
        {
            RuneItemGuid,
            RuneItemDataGuid,
            RuneActionGuid,
            RightProjectileGuid,
            LeftProjectileGuid,
        };

        internal static long FrameToRawFp(int frame) =>
            (frame * RawFpOne + TargetFps / 2) / TargetFps;

        internal static long SecondsToRawFp(double seconds) =>
            double.IsNaN(seconds) || double.IsInfinity(seconds)
                ? 0L
                : (long)Math.Round(seconds * RawFpOne);

        internal static bool IsDualThrowProjectileGuid(long guid) =>
            guid == RightProjectileGuid || guid == LeftProjectileGuid;

        internal static int GetProjectileSideSign(long projectileGuid) =>
            projectileGuid == LeftProjectileGuid ? -1 : 1;

        internal static DualThrowRegistrationDecision DecideProjectileRegistration(bool templateExported, bool cloneAlreadyPresent)
        {
            if (!templateExported) return DualThrowRegistrationDecision.Fail;
            return cloneAlreadyPresent ? DualThrowRegistrationDecision.Reuse : DualThrowRegistrationDecision.Add;
        }

        internal static bool IsValidStorageIndex(int oneBasedIndex, int count) =>
            oneBasedIndex >= 1 && oneBasedIndex <= count;

        internal static bool NeedsProjectileFallback(bool storageReady, bool nativeResultMatchesClone) =>
            !storageReady || !nativeResultMatchesClone;

        /// <summary>
        /// Computes deterministic 3D velocity for either the Right (+1) or Left (-1) blazing nunchuck.
        /// Both sticks launch into symmetric outward-bowed arcs, cross paths through the forward target line
        /// near apex (~8.2m), flip into opposite-flank return arcs, and accelerate home to their respective palms.
        /// </summary>
        internal static void ComputeTwinBoomerangVelocity(
            double stateTimeSec,
            bool returning,
            double turnTimeSec,
            double curX, double curY, double curZ,
            double handTargetX, double handTargetY, double handTargetZ,
            double launchDirX, double launchDirZ,
            int sideSign,
            double catchRadius,
            out double vx, out double vy, out double vz,
            out bool shouldCatch)
        {
            shouldCatch = false;
            int sign = sideSign < 0 ? -1 : 1;

            if (!double.IsFinite(stateTimeSec)) stateTimeSec = 0.0;
            if (!double.IsFinite(turnTimeSec) || turnTimeSec <= 0.02) turnTimeSec = OutboundTurnSeconds;

            double dx = handTargetX - curX;
            double dy = handTargetY - curY;
            double dz = handTargetZ - curZ;
            double distSq = dx * dx + dy * dy + dz * dz;

            double safeCatch = double.IsFinite(catchRadius) && catchRadius > 0.1 ? catchRadius : CatchRadius;
            if (returning && (distSq <= safeCatch * safeCatch || distSq <= 1e-6))
            {
                vx = vy = vz = 0.0;
                shouldCatch = true;
                return;
            }

            // Normalize launch forward direction in XZ plane.
            double dirLen = Math.Sqrt(launchDirX * launchDirX + launchDirZ * launchDirZ);
            if (!double.IsFinite(dirLen) || dirLen < 1e-4)
            {
                double hDist = Math.Sqrt(dx * dx + dz * dz);
                if (hDist > 1e-4) { launchDirX = -dx / hDist; launchDirZ = -dz / hDist; }
                else { launchDirX = 0.0; launchDirZ = 1.0; }
            }
            else
            {
                launchDirX /= dirLen;
                launchDirZ /= dirLen;
            }

            // Right-handed XZ perpendicular: +1 points right of launchDir, -1 points left of launchDir.
            double sidePerpX = launchDirZ * sign;
            double sidePerpZ = -launchDirX * sign;

            double turnStart = Math.Min(TurnStartSeconds, turnTimeSec * 0.80);
            double turnEnd = Math.Max(turnTimeSec + 0.12, TurnEndSeconds);
            if (turnTimeSec < OutboundTurnSeconds - 0.02)
                turnEnd = turnTimeSec + 0.12; // early wall bounce transitions briskly

            if (!returning && stateTimeSec < turnStart)
            {
                // Phase 1: Outbound pincer curve — bows outward first (u < 0.48), then sweeps inward toward centerline!
                double u = turnStart > 1e-4 ? Math.Clamp(stateTimeSec / turnStart, 0.0, 1.0) : 1.0;
                double fwdSpeed = OutboundInitialSpeed - (OutboundInitialSpeed - OutboundApexForwardSpeed) * (u * u);
                double lateralWave = Math.Cos(Math.PI * u); // +1 at launch (outward) -> -1 near apex (inward cross!)
                double latSpeed = lateralWave >= 0.0
                    ? LateralSweepOutSpeed * lateralWave
                    : LateralCrossCenterSpeed * lateralWave;

                vx = launchDirX * fwdSpeed + sidePerpX * latSpeed;
                vy = 0.0;
                vz = launchDirZ * fwdSpeed + sidePerpZ * latSpeed;
                return;
            }

            double dist = Math.Sqrt(Math.Max(distSq, 1e-6));
            double toHomeX = dx / dist;
            double toHomeY = dy / dist;
            double toHomeZ = dz / dist;

            if (stateTimeSec < turnEnd)
            {
                // Phase 2: Crossing apex U-turn — crosses centerline onto opposite flank and bends smoothly homeward.
                double span = Math.Max(0.05, turnEnd - turnStart);
                double v = Math.Clamp((stateTimeSec - turnStart) / span, 0.0, 1.0);
                double crossSpeed = -LateralCrossCenterSpeed * Math.Sin(Math.PI * v);

                if (!returning)
                {
                    double fwd = OutboundApexForwardSpeed * (1.0 - v);
                    vx = launchDirX * fwd + sidePerpX * crossSpeed;
                    vy = 0.0;
                    vz = launchDirZ * fwd + sidePerpZ * crossSpeed;
                }
                else
                {
                    double retSpan = Math.Max(0.04, turnEnd - turnTimeSec);
                    double retBlend = Math.Clamp((stateTimeSec - turnTimeSec) / retSpan, 0.0, 1.0);
                    double retSpeed = ReturnStartSpeed * retBlend;
                    vx = toHomeX * retSpeed + sidePerpX * (crossSpeed * (1.0 - 0.5 * retBlend));
                    vy = toHomeY * retSpeed;
                    vz = toHomeZ * retSpeed + sidePerpZ * (crossSpeed * (1.0 - 0.5 * retBlend));
                }
                return;
            }

            // Phase 3: High-speed accelerating homing return straight into the corresponding hand palm.
            double ramp = Math.Clamp((stateTimeSec - turnEnd) / 0.34, 0.0, 1.0);
            double homeSpeed = ReturnStartSpeed + (ReturnMaxSpeed - ReturnStartSpeed) * ramp;
            vx = toHomeX * homeSpeed;
            vy = toHomeY * homeSpeed;
            vz = toHomeZ * homeSpeed;
        }

        internal static void ComputeOwnerHandTarget(
            double ownerX, double ownerY, double ownerZ,
            double forwardX, double forwardZ,
            int sideSign,
            out double targetX, out double targetY, out double targetZ)
        {
            int sign = sideSign < 0 ? -1 : 1;
            double len = Math.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            double rightX = len > 1e-4 ? forwardZ / len : 1.0;
            double rightZ = len > 1e-4 ? -forwardX / len : 0.0;

            targetX = ownerX + rightX * (HandSocketLateralOffset * sign);
            targetY = ownerY + HandSocketHeightOffset;
            targetZ = ownerZ + rightZ * (HandSocketLateralOffset * sign);
        }

        /// <summary>
        /// Evaluates how strongly the flying nunchuck is turning at its apex (0 = straight high-speed flight,
        /// 1 = peak apex whip turnaround), driving dynamic chain flex on the airborne 9-link rig.
        /// </summary>
        internal static float EvaluateApexTurnFlexFactor(float stateTimeSec, float turnTimeSec)
        {
            if (!float.IsFinite(stateTimeSec) || !float.IsFinite(turnTimeSec)) return 0f;
            float diff = MathF.Abs(stateTimeSec - turnTimeSec);
            const float halfWindow = 0.18f;
            if (diff >= halfWindow) return 0f;
            float u = 1f - diff / halfWindow;
            return u * u * (3f - 2f * u);
        }

        /// <summary>
        /// Computes the local-space 3D poses of Grip, Link_0..Link_(N-1), FarHandle, and both outer baton tips
        /// inside a spinning ProjectileView so each thrown nunchuck flies as an articulated centrifugal V-whip.
        ///
        /// Mesh conventions verified on nunchuckA_MDL (T-123):
        /// - GripMesh has vertices in y ∈ [-0.7237, -0.2150] (inner chain ring at y = -0.245, outer butt tip at y = -0.723).
        /// - LinkMeshes[0..8] are zero-centered at each link's pivot along local Y.
        /// - FarHandleMesh is zero-shifted to its inner cap (y = 0 at chain joint, outer tip at y = +FarLen ≈ +0.48).
        /// </summary>
        internal static void ComputeFlyingNunchuckPose(
            float spinAngleDeg,
            int sideSign,
            float apexTurnFactor,
            float gripInnerJointY,
            float gripOuterTipY,
            float chainHalfSpan,
            float farHandleLen,
            FlyingNunchuckPoseOutput output)
        {
            if (output == null) return;
            int sign = sideSign < 0 ? -1 : 1;
            float safeSpin = float.IsFinite(spinAngleDeg) ? spinAngleDeg : 0f;
            float flex = Math.Clamp(float.IsFinite(apexTurnFactor) ? apexTurnFactor : 0f, 0f, 1f);

            float halfSpreadDeg = StraightHalfSpreadDeg + (ApexTurnHalfSpreadDeg - StraightHalfSpreadDeg) * flex;
            output.HalfSpreadAngleDeg = halfSpreadDeg;

            // Banked spin plane: tilts opposite for left/right sticks, spinning around tilted Y axis.
            ChainQuat bankRot = EulerDeg(0f, 0f, FlyingBankTiltDeg * sign);
            ChainQuat spinRot = AxisAngleDeg(new ChainVec3(0f, 1f, 0f), safeSpin * (-sign));
            ChainQuat frameRot = ChainQuat.Multiply(bankRot, spinRot).Normalized;
            output.SpinFrameRot = frameRot;

            // Inside the spin plane (XZ plane, Y = spin normal):
            // Chain arcs across Z ∈ [-chainSpan, +chainSpan] with slight trailing X bow (-bowX at center).
            float safeChainHalf = Math.Clamp(float.IsFinite(chainHalfSpan) ? MathF.Abs(chainHalfSpan) : 0.245f, 0.12f, 0.40f);
            float safeFarLen = Math.Clamp(float.IsFinite(farHandleLen) ? farHandleLen : 0.48f, 0.25f, 0.75f);
            float safeGripInnerY = float.IsFinite(gripInnerJointY) ? gripInnerJointY : -0.245f;
            float safeGripOuterY = float.IsFinite(gripOuterTipY) ? gripOuterTipY : -0.723f;

            float spreadRad = halfSpreadDeg * (MathF.PI / 180f);
            // Inner chain endpoints in spin-plane coordinates (X = forward/radial bow, Z = symmetric baton spread):
            float endZ = safeChainHalf * MathF.Sin(spreadRad);
            float bowDepth = safeChainHalf * (0.28f + 0.42f * flex);

            ChainVec3 jointAPlane = new(bowDepth * 0.35f, 0f, -endZ);
            ChainVec3 jointBPlane = new(bowDepth * 0.35f, 0f, +endZ);
            ChainVec3 midControlPlane = new(-bowDepth, 0f, 0f);

            // Outward radial directions for Baton A (-Z wing) and Baton B (+Z wing) in spin-plane XZ:
            ChainVec3 dirOutAPlane = new ChainVec3(MathF.Cos(spreadRad), 0f, -MathF.Sin(spreadRad)).Normalized;
            ChainVec3 dirOutBPlane = new ChainVec3(MathF.Cos(spreadRad), 0f, +MathF.Sin(spreadRad)).Normalized;

            ChainVec3 jointA = frameRot.Rotate(jointAPlane);
            ChainVec3 jointB = frameRot.Rotate(jointBPlane);
            ChainVec3 dirOutA = frameRot.Rotate(dirOutAPlane).Normalized;
            ChainVec3 dirOutB = frameRot.Rotate(dirOutBPlane).Normalized;

            // GripMesh: its inner ring sits at local (0, safeGripInnerY, 0) and its outer butt sits at (0, safeGripOuterY, 0).
            // Since safeGripOuterY < safeGripInnerY < 0, GripMesh's -Y axis points from inner ring toward outer tip!
            // Therefore GripMesh's +Y axis should align with (-dirOutA) so local (0, safeGripInnerY, 0) lands at jointA
            // and local (0, safeGripOuterY, 0) extends outward along +dirOutA!
            ChainQuat gripRot = ChainQuat.Multiply(
                ChainQuat.FromToRotation(ChainVec3.Up, -dirOutA),
                frameRot).Normalized;
            // Solve gripPos + gripRot * (0, safeGripInnerY, 0) = jointA:
            ChainVec3 gripInnerOffset = gripRot.Rotate(new ChainVec3(0f, safeGripInnerY, 0f));
            ChainVec3 gripPos = jointA - gripInnerOffset;
            ChainVec3 tipA = gripPos + gripRot.Rotate(new ChainVec3(0f, safeGripOuterY, 0f));

            // FarHandleMesh: its inner joint is at local (0, 0, 0) and outer tip is at local (0, +safeFarLen, 0).
            // Align +Y with +dirOutB!
            ChainQuat farRot = ChainQuat.Multiply(
                ChainQuat.FromToRotation(ChainVec3.Up, dirOutB),
                frameRot).Normalized;
            ChainVec3 farPos = jointB;
            ChainVec3 tipB = farPos + farRot.Rotate(new ChainVec3(0f, safeFarLen, 0f));

            output.GripLocalPos = gripPos;
            output.GripLocalRot = gripRot;
            output.FarLocalPos = farPos;
            output.FarLocalRot = farRot;
            output.TipALocalPos = tipA;
            output.TipBLocalPos = tipB;

            // Place all N chain links smoothly along the quadratic Bezier curve from jointAPlane -> midControlPlane -> jointBPlane,
            // alternating 90° axial roll around the tangent just like real interlocking chain links!
            int nLinks = output.LinkLocalPos.Length;
            for (int i = 0; i < nLinks; ++i)
            {
                float t = (i + 0.5f) / Math.Max(1, nLinks);
                float omt = 1f - t;
                ChainVec3 pPlane = jointAPlane * (omt * omt) + midControlPlane * (2f * omt * t) + jointBPlane * (t * t);
                ChainVec3 tangentPlane = (midControlPlane - jointAPlane) * (2f * omt) + (jointBPlane - midControlPlane) * (2f * t);
                ChainVec3 tangent = frameRot.Rotate(tangentPlane).Normalized;
                if (tangent.LengthSquared < 1e-6f) tangent = ChainVec3.Up;

                ChainQuat alignRot = ChainQuat.FromToRotation(ChainVec3.Up, tangent);
                ChainQuat twist = (i & 1) == 1
                    ? AxisAngleDeg(tangent, 90f)
                    : ChainQuat.Identity;
                output.LinkLocalPos[i] = frameRot.Rotate(pPlane);
                output.LinkLocalRot[i] = ChainQuat.Multiply(twist, alignRot).Normalized;
            }
        }

        /// <summary>
        /// Evaluates the C1-continuous upper-body &amp; dual-arm martial-arts throw/stance/catch pose.
        /// </summary>
        internal static DualThrowChoreographyPose EvaluateChoreography(
            float elapsedSec,
            float totalDurationSec,
            bool rightAirborne,
            bool leftAirborne,
            float rightCatchAgeSec,
            float leftCatchAgeSec)
        {
            float dur = float.IsFinite(totalDurationSec) && totalDurationSec > 0.4f
                ? totalDurationSec
                : (float)TotalDurationSeconds;
            if (!float.IsFinite(elapsedSec) || elapsedSec < 0f || elapsedSec >= dur)
                return default;

            // Smooth overall envelope: quick 0.08s martial snap-in, smooth cosine release over last 0.36s.
            float fadeIn = SmoothStep(0f, 0.08f, elapsedSec);
            float fadeOut = 1f - SmoothStep(dur - 0.36f, dur, elapsedSec);
            float weight = Math.Clamp(fadeIn * fadeOut, 0f, 1f);
            if (weight <= 1e-4f)
                return default;

            // Keyframe anchors (in seconds):
            // 0.00..0.29s: Phase 1 — Cross-chest coiled windup + blazing wrist spin
            // 0.29..0.46s: Phase 2 — Explosive twin cross-whip release (Right peaks @ 0.34s, Left peaks @ 0.38s)
            // 0.46..1.25s: Phase 3 — Open twin-tiger martial tracking stance
            // 1.25..dur  : Phase 4 — Return to combat guard + independent catch recoil impulses
            var coilTorso = new EulerDelta(-12f, -6f, 0f);
            var hurlTorso = new EulerDelta(19f, 4f, 0f);
            var stanceTorso = new EulerDelta(8f, 0f, 0f);

            EulerDelta torso;
            if (elapsedSec < 0.29f)
                torso = EulerDelta.Lerp(EulerDelta.Zero, coilTorso, SmoothStep(0f, 0.29f, elapsedSec));
            else if (elapsedSec < 0.44f)
                torso = EulerDelta.Lerp(coilTorso, hurlTorso, SmoothStep(0.29f, 0.44f, elapsedSec));
            else if (elapsedSec < 0.72f)
                torso = EulerDelta.Lerp(hurlTorso, stanceTorso, SmoothStep(0.44f, 0.72f, elapsedSec));
            else
                torso = EulerDelta.Lerp(stanceTorso, EulerDelta.Zero, SmoothStep(1.22f, dur, elapsedSec));

            // Wrist figure-8 whirl during windup while sticks are still in hand:
            float whirlPhase = elapsedSec < 0.34f ? MathF.Sin(elapsedSec * 36f) : 0f;
            float windupFactor = 1f - SmoothStep(0.27f, 0.36f, elapsedSec);

            // Right Arm trajectory (crossed low-left across chest -> explosive forward-right whip @ 0.33s -> tracking palm):
            EulerDelta rShoulder, rUpper, rFore, rHand;
            {
                var rWindSh = new EulerDelta(-8f, -22f, 10f);
                var rWindUp = new EulerDelta(28f, -48f, -24f);
                var rWindFo = new EulerDelta(42f, -18f, 0f);
                var rWindHd = new EulerDelta(whirlPhase * 38f * windupFactor, 15f, whirlPhase * 28f * windupFactor);

                var rHurlSh = new EulerDelta(14f, 26f, -12f);
                var rHurlUp = new EulerDelta(-34f, 38f, 22f);
                var rHurlFo = new EulerDelta(-26f, 12f, 8f);
                var rHurlHd = new EulerDelta(-32f, 18f, -16f);

                var rTrackSh = new EulerDelta(6f, 12f, -6f);
                var rTrackUp = new EulerDelta(-18f, 20f, 12f);
                var rTrackFo = new EulerDelta(16f, 6f, 4f);
                var rTrackHd = new EulerDelta(14f, 8f, -8f);

                if (elapsedSec < 0.28f)
                {
                    float u = SmoothStep(0f, 0.28f, elapsedSec);
                    rShoulder = EulerDelta.Lerp(EulerDelta.Zero, rWindSh, u);
                    rUpper = EulerDelta.Lerp(EulerDelta.Zero, rWindUp, u);
                    rFore = EulerDelta.Lerp(EulerDelta.Zero, rWindFo, u);
                    rHand = rWindHd.Scale(u);
                }
                else if (elapsedSec < 0.42f)
                {
                    float u = SmoothStep(0.28f, 0.42f, elapsedSec);
                    rShoulder = EulerDelta.Lerp(rWindSh, rHurlSh, u);
                    rUpper = EulerDelta.Lerp(rWindUp, rHurlUp, u);
                    rFore = EulerDelta.Lerp(rWindFo, rHurlFo, u);
                    rHand = EulerDelta.Lerp(rWindHd, rHurlHd, u);
                }
                else
                {
                    float u = SmoothStep(0.42f, 0.68f, elapsedSec);
                    rShoulder = EulerDelta.Lerp(rHurlSh, rTrackSh, u);
                    rUpper = EulerDelta.Lerp(rHurlUp, rTrackUp, u);
                    rFore = EulerDelta.Lerp(rHurlFo, rTrackFo, u);
                    rHand = EulerDelta.Lerp(rHurlHd, rTrackHd, u);
                }

                float rCatchImpulse = EvaluateCatchRecoil(rightCatchAgeSec);
                if (rCatchImpulse != 0f)
                {
                    rShoulder = rShoulder.Add(new EulerDelta(-8f, -12f, 4f).Scale(rCatchImpulse));
                    rUpper = rUpper.Add(new EulerDelta(18f, -16f, -10f).Scale(rCatchImpulse));
                    rFore = rFore.Add(new EulerDelta(28f, -8f, 12f).Scale(rCatchImpulse));
                    rHand = rHand.Add(new EulerDelta(34f, 0f, 24f).Scale(rCatchImpulse));
                }
            }

            // Left Arm trajectory (mirrored cross high-right across chest -> explosive forward-left whip @ 0.37s -> tracking palm):
            EulerDelta lShoulder, lUpper, lFore, lHand;
            {
                var lWindSh = new EulerDelta(-8f, 22f, -10f);
                var lWindUp = new EulerDelta(32f, 48f, 24f);
                var lWindFo = new EulerDelta(44f, 18f, 0f);
                var lWindHd = new EulerDelta(-whirlPhase * 38f * windupFactor, -15f, -whirlPhase * 28f * windupFactor);

                var lHurlSh = new EulerDelta(14f, -26f, 12f);
                var lHurlUp = new EulerDelta(-34f, -38f, -22f);
                var lHurlFo = new EulerDelta(-26f, -12f, -8f);
                var lHurlHd = new EulerDelta(-32f, -18f, 16f);

                var lTrackSh = new EulerDelta(6f, -12f, 6f);
                var lTrackUp = new EulerDelta(-18f, -20f, -12f);
                var lTrackFo = new EulerDelta(16f, -6f, -4f);
                var lTrackHd = new EulerDelta(14f, -8f, 8f);

                if (elapsedSec < 0.31f)
                {
                    float u = SmoothStep(0f, 0.31f, elapsedSec);
                    lShoulder = EulerDelta.Lerp(EulerDelta.Zero, lWindSh, u);
                    lUpper = EulerDelta.Lerp(EulerDelta.Zero, lWindUp, u);
                    lFore = EulerDelta.Lerp(EulerDelta.Zero, lWindFo, u);
                    lHand = lWindHd.Scale(u);
                }
                else if (elapsedSec < 0.46f)
                {
                    float u = SmoothStep(0.31f, 0.46f, elapsedSec);
                    lShoulder = EulerDelta.Lerp(lWindSh, lHurlSh, u);
                    lUpper = EulerDelta.Lerp(lWindUp, lHurlUp, u);
                    lFore = EulerDelta.Lerp(lWindFo, lHurlFo, u);
                    lHand = EulerDelta.Lerp(lWindHd, lHurlHd, u);
                }
                else
                {
                    float u = SmoothStep(0.46f, 0.72f, elapsedSec);
                    lShoulder = EulerDelta.Lerp(lHurlSh, lTrackSh, u);
                    lUpper = EulerDelta.Lerp(lHurlUp, lTrackUp, u);
                    lFore = EulerDelta.Lerp(lHurlFo, lTrackFo, u);
                    lHand = EulerDelta.Lerp(lHurlHd, lTrackHd, u);
                }

                float lCatchImpulse = EvaluateCatchRecoil(leftCatchAgeSec);
                if (lCatchImpulse != 0f)
                {
                    lShoulder = lShoulder.Add(new EulerDelta(-8f, 12f, -4f).Scale(lCatchImpulse));
                    lUpper = lUpper.Add(new EulerDelta(18f, 16f, 10f).Scale(lCatchImpulse));
                    lFore = lFore.Add(new EulerDelta(28f, 8f, -12f).Scale(lCatchImpulse));
                    lHand = lHand.Add(new EulerDelta(34f, 0f, -24f).Scale(lCatchImpulse));
                }
            }

            // Fiery glow intensity on in-hand nunchucks during windup & catch flourish:
            float windupGlow = elapsedSec < 0.38f ? SmoothStep(0.03f, 0.25f, elapsedSec) : 0f;
            float catchGlow = Math.Max(
                rightCatchAgeSec >= 0f && rightCatchAgeSec < 0.35f ? 1f - rightCatchAgeSec / 0.35f : 0f,
                leftCatchAgeSec >= 0f && leftCatchAgeSec < 0.35f ? 1f - leftCatchAgeSec / 0.35f : 0f);
            float handGlow = (!rightAirborne || !leftAirborne)
                ? Math.Clamp(Math.Max(windupGlow, catchGlow), 0f, 1f) * weight
                : 0f;

            return new DualThrowChoreographyPose(
                blendWeight: weight,
                handGlowIntensity: handGlow,
                spine2: torso.Scale(0.30f * weight),
                spine3: torso.Scale(0.35f * weight),
                spine4: torso.Scale(0.35f * weight),
                leftShoulder: lShoulder.Scale(weight),
                leftUpperArm: lUpper.Scale(weight),
                leftForearm: lFore.Scale(weight),
                leftHand: lHand.Scale(weight),
                rightShoulder: rShoulder.Scale(weight),
                rightUpperArm: rUpper.Scale(weight),
                rightForearm: rFore.Scale(weight),
                rightHand: rHand.Scale(weight));
        }

        internal static float EvaluateCatchRecoil(float catchAgeSec)
        {
            if (!float.IsFinite(catchAgeSec) || catchAgeSec < 0f || catchAgeSec > 0.24f)
                return 0f;
            return MathF.Exp(-13.5f * catchAgeSec) * MathF.Sin(20.0f * catchAgeSec);
        }

        /// <summary>
        /// Builds a double-sided tapering fire-ribbon mesh in local space around <paramref name="originWorld"/>
        /// from newest-first world-space samples.
        /// </summary>
        internal static void BuildFireRibbonGeometry(
            ReadOnlySpan<RibbonSamplePoint> newestFirstSamples,
            ChainVec3 originWorld,
            float currentTimeSec,
            float maxLifetimeSec,
            float headHalfWidth,
            float tailHalfWidth,
            FireRibbonGeometryData target)
        {
            if (target == null) return;
            int n = newestFirstSamples.Length;
            if (n < 2)
            {
                target.ActiveVertexCount = 0;
                target.ActiveIndexCount = 0;
                return;
            }

            int vertCount = n * 2;
            int quadCount = n - 1;
            int idxCount = quadCount * 12; // double-sided quads (front + back) so camera sees ribbon from any angle!

            if (target.Vertices.Length < vertCount)
            {
                target.Vertices = new ChainVec3[vertCount];
                target.UVs = new ChainVec2[vertCount];
                target.Colors = new ChainColor32[vertCount];
            }
            if (target.Triangles.Length < idxCount)
                target.Triangles = new int[idxCount];

            float safeLife = Math.Max(0.04f, maxLifetimeSec);
            for (int i = 0; i < n; ++i)
            {
                var s = newestFirstSamples[i];
                float ageNorm = Math.Clamp((currentTimeSec - s.TimeSec) / safeLife, 0f, 1f);
                float structNorm = n > 1 ? i / (float)(n - 1) : 0f;
                float t = Math.Clamp(Math.Max(ageNorm, structNorm), 0f, 1f);

                float halfW = headHalfWidth + (tailHalfWidth - headHalfWidth) * t;
                ChainVec3 relCenter = s.Center - originWorld;
                ChainVec3 offset = s.WidthAxis * halfW;

                int v0 = i * 2;
                int v1 = v0 + 1;
                target.Vertices[v0] = relCenter - offset;
                target.Vertices[v1] = relCenter + offset;
                target.UVs[v0] = new ChainVec2(1f - t, 0f);
                target.UVs[v1] = new ChainVec2(1f - t, 1f);

                ChainColor32 col = EvaluateFireGradient(t);
                target.Colors[v0] = col;
                target.Colors[v1] = col;
            }

            // Clear any leftover vertices in oversized buffer to degenerate origin so stale tris never appear
            for (int i = vertCount; i < target.Vertices.Length; ++i)
                target.Vertices[i] = default;

            int ti = 0;
            for (int q = 0; q < quadCount; ++q)
            {
                int a0 = q * 2;
                int a1 = a0 + 1;
                int b0 = a0 + 2;
                int b1 = a0 + 3;

                // Front side
                target.Triangles[ti++] = a0;
                target.Triangles[ti++] = a1;
                target.Triangles[ti++] = b1;
                target.Triangles[ti++] = a0;
                target.Triangles[ti++] = b1;
                target.Triangles[ti++] = b0;

                // Back side
                target.Triangles[ti++] = a0;
                target.Triangles[ti++] = b1;
                target.Triangles[ti++] = a1;
                target.Triangles[ti++] = a0;
                target.Triangles[ti++] = b0;
                target.Triangles[ti++] = b1;
            }
            for (int k = ti; k < target.Triangles.Length; ++k)
                target.Triangles[k] = 0;

            target.ActiveVertexCount = vertCount;
            target.ActiveIndexCount = idxCount;
        }

        internal static ChainColor32 EvaluateFireGradient(float t)
        {
            float u = Math.Clamp(float.IsFinite(t) ? t : 1f, 0f, 1f);
            // 0.00 -> White-gold core (255, 242, 175, 245)
            // 0.40 -> Blazing flame orange (255, 118, 18, 205)
            // 1.00 -> Deep crimson ember fade (185, 24, 4, 0)
            float r, g, b, a;
            if (u < 0.40f)
            {
                float k = u / 0.40f;
                r = 255f;
                g = 242f + (118f - 242f) * k;
                b = 175f + (18f - 175f) * k;
                a = 245f + (205f - 245f) * k;
            }
            else
            {
                float k = (u - 0.40f) / 0.60f;
                r = 255f + (185f - 255f) * k;
                g = 118f + (24f - 118f) * k;
                b = 18f + (4f - 18f) * k;
                a = 205f * (1f - k * k);
            }
            return new ChainColor32(
                (byte)Math.Clamp((int)MathF.Round(r), 0, 255),
                (byte)Math.Clamp((int)MathF.Round(g), 0, 255),
                (byte)Math.Clamp((int)MathF.Round(b), 0, 255),
                (byte)Math.Clamp((int)MathF.Round(a), 0, 255));
        }

        internal static float SmoothStep(float edge0, float edge1, float x)
        {
            if (edge1 <= edge0 + 1e-6f) return x >= edge1 ? 1f : 0f;
            float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        internal static ChainQuat AxisAngleDeg(ChainVec3 axis, float degrees)
        {
            ChainVec3 n = axis.Normalized;
            if (n.LengthSquared < 1e-6f || !float.IsFinite(degrees))
                return ChainQuat.Identity;
            float halfRad = degrees * (MathF.PI / 360f);
            float s = MathF.Sin(halfRad);
            float c = MathF.Cos(halfRad);
            return new ChainQuat(n.X * s, n.Y * s, n.Z * s, c).Normalized;
        }

        internal static ChainQuat EulerDeg(float pitchX, float yawY, float rollZ)
        {
            ChainQuat qx = AxisAngleDeg(new ChainVec3(1f, 0f, 0f), pitchX);
            ChainQuat qy = AxisAngleDeg(new ChainVec3(0f, 1f, 0f), yawY);
            ChainQuat qz = AxisAngleDeg(new ChainVec3(0f, 0f, 1f), rollZ);
            return ChainQuat.Multiply(qy, ChainQuat.Multiply(qx, qz)).Normalized;
        }
    }
}
