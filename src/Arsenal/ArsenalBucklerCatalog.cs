using System;

namespace Arsenal
{
    internal sealed record BucklerColliderWindowSpec(
        int StartFrame,
        int EndFrame,
        int SubDamageId,
        long ColliderGuid);

    internal sealed record ShieldActionFixSpec(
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
        int InterruptAllFrame,
        int QueueingStartFrame,
        int BoneId,
        bool AddBoomerangProjectile,
        int ProjectileReleaseFrame,
        BucklerColliderWindowSpec[] ColliderWindows);

    /// <summary>
    /// Pure-managed QDB constants, timeline/collider repair specifications, boomerang projectile
    /// tuning parameters, and Harmony hook contracts for T-087 (Buckler & shield-throw repair).
    /// Kept separate from ArsenalCatalog/ArsenalActionRepair so T-084 and T-087 merge cleanly.
    /// </summary>
    internal static class ArsenalBucklerCatalog
    {
        internal const int TargetFramerate = 60;
        internal const long RawFpOne = 65536L;

        // CharacterBoneId values (verified against Il2Cppmoon.quantum.forsaken.dll).
        internal const int CharacterBoneRightHandWeaponSocket = 1000;
        internal const int CharacterBoneLeftHandWeaponSocket = 1003;
        internal const int CharacterBoneLeftHandShieldSocket = 1006;

        // WeaponColliderIDAsset GUIDs present in shipped baseColliderData (3133862219021594104).
        internal const long WeaponColliderImpactGuid = 382900681479956968L;
        internal const long WeaponColliderImpact2mGuid = 2839166351341991137L;

        // Shipped throwAxe ProjectileDataAsset (uses throwAxeThrowableViewData 972739289946953892).
        internal const long ThrowAxeProjectileTemplateGuid = 986322588293530617L;
        internal const long ThrowAxeViewDataGuid = 972739289946953892L;

        // Dedicated runtime-cloned ProjectileData GUID (0xC000... dynamic namespace, zero QDB collision).
        internal const long BucklerThrowProjectileGuid = -4611593452416000087L;

        // Shipped shield rune ActionData & QuantumAnimationData GUIDs.
        internal const long ShieldThrowActionGuid = 1509863855119400446L;
        internal const long ShieldThrowAnimGuid = 3125558718138188711L;

        internal const long ShieldSmashActionGuid = 2391823368467527496L;
        internal const long ShieldSmashAnimGuid = 3170606150051423253L;

        internal const long MediumShieldThrowActionGuid = 1926435650713038136L;
        internal const long MediumShieldThrowAnimGuid = 770339442684570008L;

        // Boomerang flight & Captain America ricochet tuning (shield_throw / 轻盾投掷).
        internal const int ThrowReleaseFrame = 38;
        internal const double BoomerangOutboundSpeed = 42.0;
        internal const double BoomerangOutboundStartSpeed = 42.0;
        internal const double BoomerangOutboundEndSpeed = 16.0;
        internal const double BoomerangOutboundDecayMeters = 10.5;
        internal const double BoomerangTurnStartSeconds = 0.34;
        internal const double BoomerangTurnEndSeconds = 0.52;
        internal const double BoomerangLateralArcSpeed = 10.5;
        internal const double BoomerangReturnStartSpeed = 28.0;
        internal const double BoomerangReturnSpeed = 40.0;
        internal const double BoomerangOutboundSeconds = 0.42;
        internal const double BoomerangMaxSeconds = 3.2;
        internal const double BoomerangLifetimeSeconds = 3.5;
        internal const double BoomerangCatchRadius = 1.35;
        internal const float BoomerangSpinDegPerSec = 1800.0f;

        internal const int RicochetMaxBounces = 7;
        internal const int RicochetMaxHitsPerEntity = 3;
        internal const double RicochetSearchRadius = 10.0;
        internal const double RicochetMaxOwnerRadius = 16.0;
        internal const double RicochetOutboundAssistRadius = 9.5;
        internal const double RicochetOutboundAssistMinDot = 0.866; // cos(30 deg) forward cone
        internal const double RicochetOutboundAssistSpeed = 38.0;
        internal const double RicochetSpeed = 38.0;
        internal const double RicochetMinSpeed = 26.0;
        internal const double RicochetBounceSpeedStep = 3.0;
        internal const double RicochetDistanceSpeedDrag = 0.55;
        internal const double RicochetHitPassRadius = 1.25;
        internal const double RicochetHitCoreRadius = 0.45;
        internal const double RicochetPassAlongMeters = 0.30;
        internal const double RicochetProximityStaleSeconds = 0.08;
        internal const double RicochetDamageIdClearanceRadius = 1.15;
        internal const double RicochetDamageIdFallbackSeconds = 0.12;
        internal const double RicochetMinLegSeconds = 0.05;
        internal const double RicochetMaxLegSeconds = 0.70;
        internal const double RicochetBaseDamageScale = 1.20;
        internal const double RicochetBounceDecayBase = 0.82;
        internal const double RicochetBounceDecayFloor = 0.24;
        internal const double RicochetDistanceFalloffStart = 2.5;
        internal const double RicochetInitialDistanceSlope = 0.085;
        internal const double RicochetHopDistanceSlope = 0.045;
        internal const double RicochetBossScale = 1.00;
        internal const double RicochetBossReturnScale = 0.60;
        internal const double RicochetReturnSoloScale = 0.75;
        internal const double RicochetReturnPackScale = 0.55;
        internal const double RicochetMinScale = 0.25;
        internal const double RicochetMaxScale = 1.35;
        internal const double RicochetUnarmedFallbackBaseDamage = 25.0;
        internal const double RicochetBasePoiseOffset = 12.0;

        // NPC center-mass aim height (0.78m avoids overshooting short/crouching/staggered enemies).
        internal const double EnemyAimHeightMeters = 0.78;
        internal const int HealthAmountOffset = 0x10;
        internal const int HealthMaxAmountOffset = 0x40;

        internal static long FrameToRawFP(int frame) =>
            (frame * RawFpOne + TargetFramerate / 2) / TargetFramerate;

        internal static long SecondsToRawFP(double seconds) =>
            (long)Math.Round(seconds * RawFpOne);

        internal static readonly ShieldActionFixSpec[] ShieldActionFixes =
        {
            // Light shield (Buckler): 轻盾投掷 — 86f throw animation + boomerang ProjectileEvent.
            new(
                Key: "shield_throw",
                ActionGuid: ShieldThrowActionGuid,
                AnimationGuid: ShieldThrowAnimGuid,
                TotalFrames: 86,
                StartupFrames: 38,
                ActiveFrames: 22,
                RecoveryFrames: 26,
                ActiveStartFrame: 38,
                RecoveryStartFrame: 60,
                InterruptActionFrame: 64,
                InterruptAllFrame: 70,
                QueueingStartFrame: 58,
                BoneId: CharacterBoneLeftHandShieldSocket,
                AddBoomerangProjectile: true,
                ProjectileReleaseFrame: ThrowReleaseFrame,
                ColliderWindows: Array.Empty<BucklerColliderWindowSpec>()),

            // Light shield (Buckler): 轻盾猛击 — 148f smash animation, BoneId=1006 + weaponColliderImpact.
            new(
                Key: "shield_shieldSmash",
                ActionGuid: ShieldSmashActionGuid,
                AnimationGuid: ShieldSmashAnimGuid,
                TotalFrames: 148,
                StartupFrames: 52,
                ActiveFrames: 18,
                RecoveryFrames: 78,
                ActiveStartFrame: 52,
                RecoveryStartFrame: 70,
                InterruptActionFrame: 78,
                InterruptAllFrame: 92,
                QueueingStartFrame: 72,
                BoneId: CharacterBoneLeftHandShieldSocket,
                AddBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                ColliderWindows: new[]
                {
                    new BucklerColliderWindowSpec(52, 70, 0, WeaponColliderImpactGuid),
                }),

            // Medium shield: 盾击挥抛 — full 344f throw+boomerang animation, BoneId=1006 + 3-hit colliders.
            new(
                Key: "shield_shieldThrow",
                ActionGuid: MediumShieldThrowActionGuid,
                AnimationGuid: MediumShieldThrowAnimGuid,
                TotalFrames: 344,
                StartupFrames: 42,
                ActiveFrames: 236,
                RecoveryFrames: 66,
                ActiveStartFrame: 42,
                RecoveryStartFrame: 278,
                InterruptActionFrame: 280,
                InterruptAllFrame: 296,
                QueueingStartFrame: 270,
                BoneId: CharacterBoneLeftHandShieldSocket,
                AddBoomerangProjectile: false,
                ProjectileReleaseFrame: 0,
                ColliderWindows: new[]
                {
                    new BucklerColliderWindowSpec(42, 73, 0, WeaponColliderImpactGuid),
                    new BucklerColliderWindowSpec(110, 173, 1, WeaponColliderImpactGuid),
                    new BucklerColliderWindowSpec(174, 218, 2, WeaponColliderImpactGuid),
                    new BucklerColliderWindowSpec(219, 274, 3, WeaponColliderImpactGuid),
                }),
        };

        private const string Q = "Il2CppQuantum.";
        private const string F = "Il2CppMoon.Forsaken.";
        private const string D = "Il2CppPhoton.Deterministic.";

        // Exact Harmony hook contracts installed by ArsenalBucklerRepair and audited by tools/ArsenalHookAudit.
        internal static readonly HookContract[] BucklerHooks =
        {
            new(Q + "ProjectileData", "UpdateReleasedProjectile", "Void", new[] { Q + "Frame", Q + "EntityRef", D + "FP" }),
            new(Q + "ProjectileData", "ShouldMissileStop", "System.Boolean", new[] { Q + "Frame", Q + "EntityRef" }),
            new(F + "HeroShieldView", "OnEquip", "Void", Array.Empty<string>()),
            new(F + "HeroShieldView", "OnUnequip", "Void", Array.Empty<string>()),
            new(F + "HeroShieldView", "OnReturnedToPool", "Void", Array.Empty<string>()),
            new(F + "HeroShieldView", "OnUpdate", "Void", new[] { "System.Single" }),
            new(F + "ProjectileView", "OnBoundToEntity", "Void", new[] { Q + "Frame", Q + "EntityRef" }),
            new(F + "ProjectileView", "OnProjectileReleased", "Void", Array.Empty<string>()),
            new(F + "ProjectileView", "OnUpdate", "Void", new[] { "Il2CppMoon.TheLoop.ViewFrame", Q + "Frame", Q + "EntityRef", "System.Single" }),
            new(F + "ProjectileView", "OnProjectileStopped", "Void", new[] { Q + "ProjectileStopData" }),
            new(F + "ProjectileView", "OnUnboundFromEntity", "Void", Array.Empty<string>()),
            new(F + "ProjectileView", "OnReturnedToPool", "Void", Array.Empty<string>()),
            // T-087 Round 3: last-resort guard for an unregistered clone (ActionData::GetProjectileData, RVA 05B8EE80).
            new(Q + "ActionData", "GetProjectileData", Q + "ProjectileData", new[] { Q + "Frame", Q + "EntityRef", Q + "ActionProjectileEvent" }),
            // T-131 Round 5: re-time 22-record MoonTimeline audio/shake entries on start to match Bone 1006 / shockwave cues.
            new(F + "TimelineActionView", "OnStartView", "Void", Array.Empty<string>()),
        };
    }
}
