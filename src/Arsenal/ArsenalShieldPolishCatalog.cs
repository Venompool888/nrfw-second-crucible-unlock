using System;
using System.Collections.Generic;

namespace Arsenal
{
    internal sealed record ShieldTimeScaleSpec(
        int StartFrame,
        int EndFrame,
        double BaseLine,
        int EaseIn,
        int EaseInFrames,
        int EaseOut,
        int EaseOutFrames);

    internal sealed record ShieldCurveWindowSpec(
        int CurveId,
        int StartFrame,
        int EndFrame,
        double PeakValue,
        int RampInFrames,
        int RampOutFrames);

    internal sealed record ShieldExtraSectionSpec(
        int SectionId,
        int StartFrame,
        int EndFrame);

    internal sealed record ShieldColliderSpec(
        int StartFrame,
        int EndFrame,
        int SubDamageId,
        long ColliderGuid,
        bool UseAlternateStrike,
        double DamageCompoundingMod,
        double BasePoiseOffset,
        double KickbackMulti,
        bool KnockDown,
        int AttackDirection);

    internal sealed record ShieldShockwaveSpec(
        int SpawnFrame,
        int UnspawnFrame,
        double ForwardOffsetMeters);

    internal sealed record ShieldViewCueSpec(
        int Frame,
        float ShakeStrength,
        bool PlayImpactAudio);

    internal sealed record ShieldRunePolishSpec(
        string Key,
        long ActionGuid,
        long AnimationGuid,
        int TotalFrames,
        int StartupFrames,
        int ActiveFrames,
        int RecoveryFrames,
        int ActiveStartFrame,
        int RecoveryStartFrame,
        int InterruptActionFrame,
        int InterruptMoveFrame,
        int InterruptAllFrame,
        int QueueingStartFrame,
        int BoneId,
        int FocusCostRebalance,
        int DamageSchool,
        int VisualType,
        bool BreaksBlock,
        bool Parryable,
        double PowerArmour,
        bool HasBlock,
        int BlockingItemSize,
        double BlockHalfAngleDeg,
        bool IsBoomerangProjectile,
        int ProjectileReleaseFrame,
        ShieldColliderSpec[] Colliders,
        ShieldTimeScaleSpec[] TimeScales,
        ShieldCurveWindowSpec[] SteeringWindows,
        ShieldExtraSectionSpec[] ExtraSections,
        ShieldShockwaveSpec Shockwave,
        ShieldViewCueSpec[] ViewCues);

    /// <summary>
    /// Pure-managed specifications for all 11 shield-exclusive runes (T-131):
    /// timelines, TimeScaleRegions pacing, steering curves, LeftHandShieldSocket (1006)
    /// per-hit colliders, Physical/Crush damage &amp; guard/poise/dodge mechanics,
    /// shipped seismicCrush shockwave spawns, and view feedback cue timings.
    /// </summary>
    internal static class ArsenalShieldPolishCatalog
    {
        internal const int DamageSchoolPhysical = 9;
        internal const int DamageVisualCrushLight = 4;
        internal const int DamageVisualCrushHeavy = 5;

        internal const int BlockingItemSizeSmall = 1;
        internal const int BlockingItemSizeMedium = 2;
        internal const int BlockingItemSizeGreat = 4;

        internal const int ParryableModeInherit = 0;
        internal const int ParryableModeForceParryable = 1;
        internal const int ParryableModeForceNonParryable = 2;

        internal const int AttackDirectionOmnidirectional = 0;
        internal const int AttackDirectionThrust = 1;
        internal const int AttackDirectionLeft = 2;
        internal const int AttackDirectionRight = 3;
        internal const int AttackDirectionOverhead = 4;

        internal const int SectionInterruptibleByAll = 2;
        internal const int SectionInterruptibleByMovement = 3;
        internal const int SectionInterruptibleByAction = 4;
        internal const int SectionInterruptibleByNextAttack = 6;
        internal const int SectionInvincibility = 7;
        internal const int SectionAllowActionQueueing = 10;
        internal const int SectionLeapMovingUp = 28;
        internal const int SectionLeapMovingDown = 29;
        internal const int SectionDodging = 31;
        internal const int SectionInAir = 36;
        internal const int SectionImmunitySturdy = 45;

        internal const int CurveIdRotateToTargetMultiplier = 3;
        internal const int EasingLinear = 0;
        internal const int EasingInOutQuad = 6;

        internal const long WeaponColliderImpactGuid = ArsenalCatalog.WeaponColliderImpactGuid;
        internal const long WeaponColliderImpact2mGuid = ArsenalCatalog.WeaponColliderImpact2mGuid;
        internal const long SeismicCrushCascadeGuid = ArsenalCatalog.SeismicCrushCascadeGuid;
        internal const int LeftHandShieldBoneId = ArsenalCatalog.CharacterBoneLeftHandShieldSocket;

        internal static readonly ShieldRunePolishSpec[] All =
        {
            // ---- Greatshields (4) --------------------------------------------------------------
            new(
                Key: "shield_pushBack",
                ActionGuid: 1856462506922076574L,
                AnimationGuid: 1746919430626196658L,
                TotalFrames: 191,
                StartupFrames: 28,
                ActiveFrames: 78,
                RecoveryFrames: 85,
                ActiveStartFrame: 28,
                RecoveryStartFrame: 106,
                InterruptActionFrame: 108,
                InterruptMoveFrame: 120,
                InterruptAllFrame: 132,
                QueueingStartFrame: 28,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 75,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushHeavy,
                BreaksBlock: true,
                Parryable: false,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(29, 36, 0, WeaponColliderImpactGuid, true, -0.25, 1.5, 2.0, false, AttackDirectionThrust),
                    new ShieldColliderSpec(91, 104, 1, WeaponColliderImpactGuid, true, 0.25, 3.0, 3.2, true, AttackDirectionOmnidirectional),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(44, 86, 1.22, EasingInOutQuad, 6, EasingInOutQuad, 6),
                    new ShieldTimeScaleSpec(132, 190, 1.40, EasingInOutQuad, 6, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 28, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 44, 90, 1.0, 5, 5),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionImmunitySturdy, 24, 106),
                },
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(30, 0.0f, true),
                    new ShieldViewCueSpec(99, 0.0f, true),
                }),

            new(
                Key: "shield_shieldRush",
                ActionGuid: 2419142986628841105L,
                AnimationGuid: 467299066396993307L,
                TotalFrames: 190,
                StartupFrames: 44,
                ActiveFrames: 91,
                RecoveryFrames: 55,
                ActiveStartFrame: 44,
                RecoveryStartFrame: 135,
                InterruptActionFrame: 137,
                InterruptMoveFrame: 145,
                InterruptAllFrame: 152,
                QueueingStartFrame: 44,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 75,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushHeavy,
                BreaksBlock: true,
                Parryable: false,
                PowerArmour: 1.0,
                HasBlock: true,
                BlockingItemSize: BlockingItemSizeGreat,
                BlockHalfAngleDeg: 75.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(50, 114, 0, WeaponColliderImpactGuid, true, -0.30, 1.5, 1.8, false, AttackDirectionThrust),
                    new ShieldColliderSpec(115, 131, 1, WeaponColliderImpactGuid, true, 0.25, 3.0, 3.0, true, AttackDirectionThrust),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 38, 1.18, EasingLinear, 0, EasingInOutQuad, 6),
                    new ShieldTimeScaleSpec(140, 189, 1.35, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 44, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 45, 120, 0.45, 4, 6),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionImmunitySturdy, 36, 134),
                },
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(54, 0.0f, true),
                    new ShieldViewCueSpec(116, 0.0f, true),
                }),

            new(
                Key: "shield_specialMultiHit",
                ActionGuid: 2700578419439406313L,
                AnimationGuid: 3665480330505221805L,
                TotalFrames: 141,
                StartupFrames: 44,
                ActiveFrames: 52,
                RecoveryFrames: 45,
                ActiveStartFrame: 44,
                RecoveryStartFrame: 96,
                InterruptActionFrame: 98,
                InterruptMoveFrame: 108,
                InterruptAllFrame: 114,
                QueueingStartFrame: 44,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 75,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushHeavy,
                BreaksBlock: true,
                Parryable: false,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(44, 56, 0, WeaponColliderImpactGuid, true, -0.35, 1.5, 1.5, false, AttackDirectionOverhead),
                    new ShieldColliderSpec(85, 95, 1, WeaponColliderImpactGuid, true, -0.05, 2.5, 2.2, true, AttackDirectionOverhead),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 38, 1.18, EasingLinear, 0, EasingInOutQuad, 6),
                    new ShieldTimeScaleSpec(56, 82, 1.32, EasingInOutQuad, 5, EasingInOutQuad, 5),
                    new ShieldTimeScaleSpec(106, 140, 1.45, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 42, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 56, 84, 1.0, 5, 5),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionImmunitySturdy, 36, 96),
                },
                Shockwave: new ShieldShockwaveSpec(89, 101, 1.0),
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(46, 0.0f, true),
                    new ShieldViewCueSpec(89, 0.0f, true),
                }),

            new(
                Key: "shield_specialMultiHitThreeHit",
                ActionGuid: 275304906962451527L,
                AnimationGuid: 3859251441562651059L,
                TotalFrames: 208,
                StartupFrames: 44,
                ActiveFrames: 115,
                RecoveryFrames: 49,
                ActiveStartFrame: 44,
                RecoveryStartFrame: 159,
                InterruptActionFrame: 161,
                InterruptMoveFrame: 170,
                InterruptAllFrame: 176,
                QueueingStartFrame: 44,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 100,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushHeavy,
                BreaksBlock: true,
                Parryable: false,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(44, 56, 0, WeaponColliderImpactGuid, true, -0.40, 8.0, 1.4, false, AttackDirectionOverhead),
                    new ShieldColliderSpec(82, 96, 1, WeaponColliderImpactGuid, true, -0.25, 14.0, 2.0, true, AttackDirectionOverhead),
                    new ShieldColliderSpec(136, 158, 2, WeaponColliderImpactGuid, true, 0.05, 16.0, 2.8, true, AttackDirectionRight),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 38, 1.18, EasingLinear, 0, EasingInOutQuad, 6),
                    new ShieldTimeScaleSpec(56, 82, 1.32, EasingInOutQuad, 5, EasingInOutQuad, 5),
                    new ShieldTimeScaleSpec(96, 132, 1.30, EasingInOutQuad, 6, EasingInOutQuad, 6),
                    new ShieldTimeScaleSpec(166, 207, 1.45, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 42, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 56, 83, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 96, 135, 1.0, 5, 5),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionImmunitySturdy, 36, 158),
                },
                Shockwave: new ShieldShockwaveSpec(89, 101, 1.1),
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(46, 0.0f, true),
                    new ShieldViewCueSpec(89, 0.0f, true),
                    new ShieldViewCueSpec(138, 0.0f, true),
                }),

            // ---- Medium shields (5) ------------------------------------------------------------
            new(
                Key: "shield_charge",
                ActionGuid: 1104661929174562390L,
                AnimationGuid: 4456857614621291715L,
                // charge.qanim is 400f raw with a 2.17s dead freeze at f200..330; trim cleanly at 220f.
                TotalFrames: 220,
                StartupFrames: 56,
                ActiveFrames: 132,
                RecoveryFrames: 32,
                ActiveStartFrame: 56,
                RecoveryStartFrame: 188,
                InterruptActionFrame: 190,
                InterruptMoveFrame: 196,
                InterruptAllFrame: 202,
                QueueingStartFrame: 56,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 50,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushLight,
                BreaksBlock: true,
                Parryable: false,
                PowerArmour: 1.0,
                HasBlock: true,
                BlockingItemSize: BlockingItemSizeMedium,
                BlockHalfAngleDeg: 60.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(60, 124, 0, WeaponColliderImpactGuid, true, -0.30, 10.0, 2.4, true, AttackDirectionThrust),
                    new ShieldColliderSpec(125, 184, 1, WeaponColliderImpactGuid, true, 0.00, 14.0, 2.8, true, AttackDirectionThrust),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 52, 1.20, EasingLinear, 0, EasingInOutQuad, 6),
                    new ShieldTimeScaleSpec(190, 219, 1.35, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 55, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 56, 182, 0.45, 4, 6),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionImmunitySturdy, 52, 186),
                },
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(62, 0.0f, true),
                    new ShieldViewCueSpec(134, 0.0f, true),
                }),

            new(
                Key: "shield_specialDash",
                ActionGuid: 492988636708932084L,
                AnimationGuid: 4504253633832109390L,
                TotalFrames: 162,
                StartupFrames: 36,
                ActiveFrames: 66,
                RecoveryFrames: 60,
                ActiveStartFrame: 36,
                RecoveryStartFrame: 102,
                InterruptActionFrame: 104,
                InterruptMoveFrame: 114,
                InterruptAllFrame: 122,
                QueueingStartFrame: 36,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 50,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushLight,
                BreaksBlock: false,
                Parryable: true,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(38, 79, 0, WeaponColliderImpactGuid, true, -0.35, 6.0, 1.6, false, AttackDirectionThrust),
                    new ShieldColliderSpec(80, 100, 1, WeaponColliderImpactGuid, true, 0.00, 12.0, 2.6, true, AttackDirectionOverhead),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 32, 1.18, EasingLinear, 0, EasingInOutQuad, 5),
                    new ShieldTimeScaleSpec(112, 161, 1.40, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 35, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 36, 94, 0.50, 4, 5),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionImmunitySturdy, 34, 100),
                },
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(40, 0.0f, true),
                    new ShieldViewCueSpec(82, 0.0f, true),
                }),

            new(
                Key: "shield_specialDodge",
                ActionGuid: 2437118604898205902L,
                AnimationGuid: 3349743120352410749L,
                TotalFrames: 136,
                StartupFrames: 60,
                ActiveFrames: 28,
                RecoveryFrames: 48,
                ActiveStartFrame: 60,
                RecoveryStartFrame: 88,
                InterruptActionFrame: 90,
                InterruptMoveFrame: 98,
                InterruptAllFrame: 106,
                QueueingStartFrame: 60,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 50,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushLight,
                BreaksBlock: false,
                Parryable: true,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(62, 87, 0, WeaponColliderImpactGuid, true, 0.45, 2.0, 2.2, false, AttackDirectionRight),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(96, 135, 1.25, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 12, 1.0, 2, 3),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 36, 68, 1.0, 4, 4),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionInvincibility, 2, 36),
                    new ShieldExtraSectionSpec(SectionDodging, 2, 36),
                },
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(72, 0.0f, true),
                }),

            new(
                Key: "shield_specialSlam",
                ActionGuid: 3773702639468295871L,
                AnimationGuid: 1233957435140880725L,
                TotalFrames: 149,
                StartupFrames: 42,
                ActiveFrames: 18,
                RecoveryFrames: 89,
                ActiveStartFrame: 42,
                RecoveryStartFrame: 60,
                InterruptActionFrame: 74,
                InterruptMoveFrame: 84,
                InterruptAllFrame: 92,
                QueueingStartFrame: 60,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 75,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushHeavy,
                BreaksBlock: true,
                Parryable: false,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(44, 58, 0, WeaponColliderImpactGuid, true, 0.25, 2.5, 2.4, true, AttackDirectionOverhead),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(60, 104, 1.45, EasingInOutQuad, 6, EasingInOutQuad, 6),
                    new ShieldTimeScaleSpec(105, 148, 1.35, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 44, 0.85, 4, 4),
                },
                ExtraSections: new[]
                {
                    new ShieldExtraSectionSpec(SectionLeapMovingUp, 8, 26),
                    new ShieldExtraSectionSpec(SectionLeapMovingDown, 27, 50),
                    new ShieldExtraSectionSpec(SectionInAir, 8, 50),
                    new ShieldExtraSectionSpec(SectionImmunitySturdy, 8, 58),
                },
                Shockwave: new ShieldShockwaveSpec(51, 63, 0.7),
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(52, 0.0f, true),
                }),

            new(
                Key: "shield_shieldThrow",
                ActionGuid: 1926435650713038136L,
                AnimationGuid: 770339442684570008L,
                TotalFrames: 344,
                StartupFrames: 42,
                ActiveFrames: 236,
                RecoveryFrames: 66,
                ActiveStartFrame: 42,
                RecoveryStartFrame: 278,
                InterruptActionFrame: 280,
                InterruptMoveFrame: 290,
                InterruptAllFrame: 296,
                QueueingStartFrame: 270,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 75,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushLight,
                BreaksBlock: false,
                Parryable: true,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(42, 73, 0, WeaponColliderImpactGuid, true, -0.55, 6.0, 1.4, false, AttackDirectionLeft),
                    new ShieldColliderSpec(110, 173, 1, WeaponColliderImpactGuid, true, -0.45, 10.0, 1.8, false, AttackDirectionRight),
                    new ShieldColliderSpec(174, 218, 2, WeaponColliderImpactGuid, true, -0.45, 10.0, 1.8, false, AttackDirectionLeft),
                    new ShieldColliderSpec(219, 274, 3, WeaponColliderImpactGuid, true, -0.30, 12.0, 2.2, false, AttackDirectionRight),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 36, 1.20, EasingLinear, 0, EasingInOutQuad, 5),
                    new ShieldTimeScaleSpec(282, 343, 1.45, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 42, 1.0, 4, 4),
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 80, 112, 1.0, 5, 5),
                },
                ExtraSections: Array.Empty<ShieldExtraSectionSpec>(),
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(53, 0.0f, true),
                    new ShieldViewCueSpec(120, 0.0f, true),
                    new ShieldViewCueSpec(190, 0.0f, true),
                    new ShieldViewCueSpec(240, 0.0f, true),
                }),

            // ---- Light shields (2) -------------------------------------------------------------
            new(
                Key: "shield_shieldSmash",
                ActionGuid: 2391823368467527496L,
                AnimationGuid: 3170606150051423253L,
                TotalFrames: 148,
                StartupFrames: 52,
                ActiveFrames: 22,
                RecoveryFrames: 74,
                ActiveStartFrame: 52,
                RecoveryStartFrame: 74,
                InterruptActionFrame: 78,
                InterruptMoveFrame: 86,
                InterruptAllFrame: 92,
                QueueingStartFrame: 70,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 25,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushLight,
                BreaksBlock: true,
                Parryable: true,
                PowerArmour: 1.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                Colliders: new[]
                {
                    new ShieldColliderSpec(52, 74, 0, WeaponColliderImpactGuid, true, 0.15, 2.5, 2.0, false, AttackDirectionThrust),
                },
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 44, 1.22, EasingLinear, 0, EasingInOutQuad, 5),
                    new ShieldTimeScaleSpec(86, 147, 1.38, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 52, 1.0, 4, 4),
                },
                ExtraSections: Array.Empty<ShieldExtraSectionSpec>(),
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(58, 0.0f, true),
                }),

            new(
                Key: "shield_throw",
                ActionGuid: 1509863855119400446L,
                AnimationGuid: 3125558718138188711L,
                TotalFrames: 86,
                StartupFrames: 38,
                ActiveFrames: 22,
                RecoveryFrames: 26,
                ActiveStartFrame: 38,
                RecoveryStartFrame: 60,
                InterruptActionFrame: 64,
                InterruptMoveFrame: 68,
                InterruptAllFrame: 72,
                QueueingStartFrame: 56,
                BoneId: LeftHandShieldBoneId,
                FocusCostRebalance: 25,
                DamageSchool: DamageSchoolPhysical,
                VisualType: DamageVisualCrushLight,
                BreaksBlock: false,
                Parryable: true,
                PowerArmour: 0.0,
                HasBlock: false,
                BlockingItemSize: 0,
                BlockHalfAngleDeg: 0.0,
                IsBoomerangProjectile: true,
                ProjectileReleaseFrame: 38,
                Colliders: Array.Empty<ShieldColliderSpec>(),
                TimeScales: new[]
                {
                    new ShieldTimeScaleSpec(0, 18, 0.78, EasingLinear, 0, EasingInOutQuad, 4),
                    new ShieldTimeScaleSpec(19, 44, 1.55, EasingInOutQuad, 5, EasingInOutQuad, 5),
                    new ShieldTimeScaleSpec(56, 85, 1.25, EasingInOutQuad, 5, EasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new ShieldCurveWindowSpec(CurveIdRotateToTargetMultiplier, 0, 38, 1.0, 3, 3),
                },
                ExtraSections: Array.Empty<ShieldExtraSectionSpec>(),
                Shockwave: null,
                ViewCues: new[]
                {
                    new ShieldViewCueSpec(38, 0.0f, true),
                }),
        };

        internal static readonly Dictionary<long, ShieldRunePolishSpec> ByActionGuid = BuildByActionGuid();

        private static Dictionary<long, ShieldRunePolishSpec> BuildByActionGuid()
        {
            var dict = new Dictionary<long, ShieldRunePolishSpec>(All.Length);
            foreach (var spec in All) dict[spec.ActionGuid] = spec;
            return dict;
        }

        /// <summary>
        /// Evaluates a smooth trapezoidal Steering/RotateToTargetMultiplier curve over [0..totalFrames].
        /// Returns (Frame, Value) keyframes in deterministic 60 FPS space.
        /// </summary>
        internal static IReadOnlyList<(int Frame, double Value)> BuildSteeringCurveKeys(
            ShieldCurveWindowSpec[] windows,
            int totalFrames)
        {
            var keys = new List<(int Frame, double Value)>();
            if (windows == null || windows.Length == 0 || totalFrames <= 0)
            {
                keys.Add((0, 0.0));
                keys.Add((Math.Max(1, totalFrames), 0.0));
                return keys;
            }

            // Sample per-frame envelope across active windows and compress redundant interior constant runs.
            var samples = new double[totalFrames + 1];
            foreach (var w in windows)
            {
                int s = Math.Max(0, w.StartFrame);
                int e = Math.Min(totalFrames, w.EndFrame);
                if (e <= s) continue;
                int rIn = Math.Max(0, Math.Min(w.RampInFrames, e - s));
                int rOut = Math.Max(0, Math.Min(w.RampOutFrames, e - s - rIn));
                for (int f = s; f <= e; ++f)
                {
                    double factor = 1.0;
                    if (rIn > 0 && f - s < rIn)
                        factor = (double)(f - s) / rIn;
                    else if (rOut > 0 && e - f < rOut)
                        factor = (double)(e - f) / rOut;
                    double v = Math.Round(w.PeakValue * factor, 4);
                    if (v > samples[f]) samples[f] = v;
                }
            }

            keys.Add((0, samples[0]));
            for (int f = 1; f < totalFrames; ++f)
            {
                if (Math.Abs(samples[f] - samples[f - 1]) > 1e-6 ||
                    Math.Abs(samples[f + 1] - samples[f]) > 1e-6)
                {
                    keys.Add((f, samples[f]));
                }
            }
            keys.Add((totalFrames, samples[totalFrames]));
            return keys;
        }

        private static double ApplyEasing(int easing, double t)
        {
            double c = Math.Clamp(t, 0.0, 1.0);
            if (easing == EasingInOutQuad)
                return c < 0.5 ? 2.0 * c * c : 1.0 - Math.Pow(-2.0 * c + 2.0, 2.0) * 0.5;
            return c;
        }

        /// <summary>
        /// Evaluates the effective timeline speed multiplier at a given 60 FPS frame index,
        /// accounting for QuantumTimeScaleRegion EaseIn/EaseOut ramps.
        /// </summary>
        internal static double EvaluateTimeScaleAtFrame(ShieldTimeScaleSpec[] regions, double frame)
        {
            if (regions == null || regions.Length == 0) return 1.0;

            double active = 1.0;
            foreach (var ts in regions)
            {
                if (frame < ts.StartFrame || frame > ts.EndFrame || ts.EndFrame <= ts.StartFrame)
                    continue;

                double factor = 1.0;
                if (ts.EaseInFrames > 0 && frame < ts.StartFrame + ts.EaseInFrames)
                    factor = ApplyEasing(ts.EaseIn, (frame - ts.StartFrame) / ts.EaseInFrames);
                else if (ts.EaseOutFrames > 0 && frame > ts.EndFrame - ts.EaseOutFrames)
                    factor = ApplyEasing(ts.EaseOut, (ts.EndFrame - frame) / ts.EaseOutFrames);

                double regionScale = 1.0 + (ts.BaseLine - 1.0) * factor;
                if (Math.Abs(regionScale - 1.0) > Math.Abs(active - 1.0))
                    active = regionScale;
            }
            return Math.Max(0.25, active);
        }

        /// <summary>
        /// Integrates actual wall-clock duration across [fromFrame, toFrame] under piecewise
        /// TimeScaleRegions at deterministic sub-frame resolution.
        /// </summary>
        internal static double ComputeScaledRealSeconds(ShieldTimeScaleSpec[] regions, double fromFrame, double toFrame)
        {
            if (toFrame <= fromFrame) return 0.0;
            const double stepFrames = 0.25;
            double totalSeconds = 0.0;
            for (double f = fromFrame; f < toFrame; f += stepFrames)
            {
                double next = Math.Min(toFrame, f + stepFrames);
                double df = next - f;
                double scale = EvaluateTimeScaleAtFrame(regions, f + df * 0.5);
                totalSeconds += (df / ArsenalCatalog.ActionFrameRate) / scale;
            }
            return totalSeconds;
        }

        /// <summary>
        /// Computes pitch-neutral Wwise seek offset (ms) compensating for any wall-clock lead
        /// accumulated by TimeScaleRegions between clipStartFrame and impactFrame without altering pitch.
        /// </summary>
        internal static int ComputePitchNeutralAudioSeekMs(ShieldTimeScaleSpec[] regions, double clipStartFrame, double impactFrame)
        {
            if (impactFrame <= clipStartFrame) return 0;
            double rawSec = (impactFrame - clipStartFrame) / ArsenalCatalog.ActionFrameRate;
            double realSec = ComputeScaledRealSeconds(regions, clipStartFrame, impactFrame);
            double driftMs = (rawSec - realSec) * 1000.0;
            return (int)Math.Clamp(Math.Round(driftMs), 0.0, 260.0);
        }

        /// <summary>
        /// Computes Quantum timeline-second TimeOffset retiming targets from Bone 1006 impact cues
        /// and local TimeScaleRegions (since TimelineActionView.OnUpdateView drives m_runningTimeline
        /// directly in Quantum frame/60 seconds), compensating local speed-up so Wwise weapon
        /// whooshes lead by 120ms real wall-clock time while unused placeholder records sit past TotalFrames.
        /// </summary>
        internal static void ComputeTimelineAudioRetiming(
            ShieldRunePolishSpec spec,
            out float[] weaponSwingStartSeconds,
            out float voiceShoutStartSeconds,
            out float muteAfterSeconds)
        {
            if (spec == null)
            {
                weaponSwingStartSeconds = Array.Empty<float>();
                voiceShoutStartSeconds = 0.05f;
                muteAfterSeconds = 12.0f;
                return;
            }

            double rawTimelineDuration = spec.TotalFrames / (double)ArsenalCatalog.ActionFrameRate;
            muteAfterSeconds = (float)Math.Max(8.0, Math.Round(rawTimelineDuration + 4.0, 2));

            var cues = spec.ViewCues ?? Array.Empty<ShieldViewCueSpec>();
            weaponSwingStartSeconds = new float[cues.Length];
            for (int i = 0; i < cues.Length; ++i)
            {
                double impactTimelineSec = cues[i].Frame / (double)ArsenalCatalog.ActionFrameRate;
                double localScale = EvaluateTimeScaleAtFrame(spec.TimeScales, Math.Max(0.0, cues[i].Frame - 4.0));
                double leadTimelineSec = 0.12 * localScale;
                weaponSwingStartSeconds[i] = (float)Math.Max(0.02, Math.Round(impactTimelineSec - leadTimelineSec, 3));
            }

            voiceShoutStartSeconds = cues.Length > 0
                ? (float)Math.Max(0.02, Math.Round(weaponSwingStartSeconds[0] - 0.05, 3))
                : 0.05f;
        }
    }

    /// <summary>
    /// Pure-managed cue tracker for ActionView playback: fires each ShieldViewCueSpec at most
    /// once per action playback, resetting cleanly when the ActionView instance changes or its
    /// clock rewinds/loops.
    /// </summary>
    internal sealed class ShieldFeedbackTracker
    {
        private IntPtr _activeViewPtr;
        private long _activeActionGuid;
        private float _lastTime = -1.0f;
        private int _firedMask;

        internal void Reset()
        {
            _activeViewPtr = IntPtr.Zero;
            _activeActionGuid = 0;
            _lastTime = -1.0f;
            _firedMask = 0;
        }

        internal void Advance(
            IntPtr viewPtr,
            long actionGuid,
            float actionViewTime,
            List<int> triggeredCueIndices)
        {
            triggeredCueIndices.Clear();
            if (viewPtr == IntPtr.Zero ||
                !ArsenalShieldPolishCatalog.ByActionGuid.TryGetValue(actionGuid, out var spec) ||
                spec.ViewCues == null ||
                spec.ViewCues.Length == 0)
            {
                Reset();
                return;
            }

            if (viewPtr != _activeViewPtr || actionGuid != _activeActionGuid || actionViewTime + 0.02f < _lastTime)
            {
                _activeViewPtr = viewPtr;
                _activeActionGuid = actionGuid;
                _firedMask = 0;
            }
            _lastTime = actionViewTime;

            for (int i = 0; i < spec.ViewCues.Length && i < 31; ++i)
            {
                int bit = 1 << i;
                if ((_firedMask & bit) != 0) continue;
                float cueSec = spec.ViewCues[i].Frame / (float)ArsenalCatalog.ActionFrameRate;
                if (actionViewTime >= cueSec)
                {
                    _firedMask |= bit;
                    triggeredCueIndices.Add(i);
                }
            }
        }
    }
}
