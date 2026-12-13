#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace NRFWJadeStaff
{
    internal sealed record JadeHookSpec(string Type, string Method, string Return, string[] Args, bool IsDeferred);

    internal sealed record JadeHitWindowSpec(
        int StartFrame,
        int EndFrame,
        int SubDamageId,
        double DamageCompoundingMod,
        double BasePoiseOffset,
        double KickbackMulti,
        bool KnockDown,
        int DamageVisualType);

    internal sealed record JadeActionTimingSpec(
        string ClipId,
        long ActionGuid,
        int TotalFrames,
        int StartupFrames,
        int ActiveFrames,
        int RecoveryFrames,
        int QueueStartFrame,
        int NextAttackStartFrame,
        int InterruptActionFrame,
        int InterruptMoveFrame,
        int InterruptAllFrame,
        int ProjectileSpawnFrame,
        int HoldBranchFrame,
        int StaminaCost,
        int FocusCost,
        double FallbackRootDeltaZ,
        double FallbackRootPeakY,
        JadeHitWindowSpec[] HitWindows);

    internal enum RazorRangHoldOutcome
    {
        Wait = 0,
        TriggerSecondThrow = 1,
        FinishInsufficientFocus = 2,
        FinishNotHeld = 3,
    }

    internal sealed class RazorRangHoldState
    {
        public int RequestId;
        public int HeldFrames;
        public long FirstHeldTimeRaw = -1;
        public bool ReleaseSeen;
        public bool BranchDecided;
        public long LastTimeRaw;
    }

    internal enum RazorRangFlightPhase
    {
        Orbit = 0,
        Straight = 1,
        Expired = 2,
    }

    internal readonly record struct RazorRangFlightStep(
        RazorRangFlightPhase Phase,
        double VelocityX,
        double VelocityY,
        double VelocityZ,
        bool EnteredStraightThisTick,
        bool ShouldAllowWallStop,
        bool ShouldExpire);

    // Pure managed policy, constants, timing specs, hold-chain state machine, and 2-phase boomerang flight solver.
    // Zero Unity/IL2CPP dependencies so offline tests and PE audits compile this file alone.
    internal static class JadeStaffPolicy
    {
        internal const string PluginName = "NRFW Jade Staff";
        internal const string Version = "0.1.0-t190.1";
        internal const string ExpectedBuildId = "22928553";
        internal const long ExpectedGameAssemblyBytes = 217805824L;
        internal const long ExpectedMetadataBytes = 31206504L;
        internal const long ExpectedQdbBytes = 553621468L;

        // Reserved DynamicExplicit GUID subspace ("JADE" = 0x4A414445).
        // Mathematically disjoint from QDB positive GUIDs, Necromancy (0x54303135/0x54303233),
        // Weapons (0x54303439), Farming (0x54303532), Exotics (0x54303539), Buckler (-4611593452416000087L),
        // and CrucibleUnlock (-6116860184272879xxL).
        internal const ulong GuidSubspaceBase = 0x00004A4144450000UL;

        internal static long DynamicGuid(int slot, ulong offset) =>
            unchecked((long)((GuidSubspaceBase + (ulong)slot * 0x10UL + offset) | 0xC000000000000000UL));

        internal static long SelectionSeed(int slot, ulong offset) =>
            unchecked((long)((GuidSubspaceBase + (ulong)slot * 0x10UL + offset) | 0x8000000000000000UL));

        internal const long WeaponItemGuid = unchecked((long)((GuidSubspaceBase + 0x0001UL) | 0xC000000000000000UL));
        internal const long WeaponItemDataGuid = unchecked((long)((GuidSubspaceBase + 0x0002UL) | 0x8000000000000000UL));
        internal const long ArmamentGuid = unchecked((long)((GuidSubspaceBase + 0x0003UL) | 0xC000000000000000UL));
        internal const long SelectionSeedId = unchecked((long)((GuidSubspaceBase + 0x0004UL) | 0x8000000000000000UL));
        internal const long ActionSelectionGuid = unchecked((long)((GuidSubspaceBase + 0x0005UL) | 0xC000000000000000UL));
        internal const long WeaponColliderGuid = unchecked((long)((GuidSubspaceBase + 0x0006UL) | 0xC000000000000000UL));

        internal const long ActionJadeB2Guid = unchecked((long)((GuidSubspaceBase + 0x0011UL) | 0xC000000000000000UL));
        internal const long ActionJadeB2124Guid = unchecked((long)((GuidSubspaceBase + 0x0012UL) | 0xC000000000000000UL));

        internal const long ActionRazorRang1Guid = unchecked((long)((GuidSubspaceBase + 0x0021UL) | 0xC000000000000000UL));
        internal const long ActionRazorRang2Guid = unchecked((long)((GuidSubspaceBase + 0x0022UL) | 0xC000000000000000UL));
        internal const long RazorRangProjectileGuid = unchecked((long)((GuidSubspaceBase + 0x0023UL) | 0xC000000000000000UL));

        internal const long RazorRangRuneItemGuid = unchecked((long)((GuidSubspaceBase + 0x0031UL) | 0xC000000000000000UL));
        internal const long RazorRangRuneItemDataGuid = unchecked((long)((GuidSubspaceBase + 0x0032UL) | 0x8000000000000000UL));

        internal static readonly long[] AllCustomActionGuids =
        {
            ActionJadeB2Guid,
            ActionJadeB2124Guid,
            ActionRazorRang1Guid,
            ActionRazorRang2Guid,
        };

        internal static readonly long[] AllCustomDynamicGuids =
        {
            WeaponItemGuid,
            WeaponItemDataGuid,
            ArmamentGuid,
            SelectionSeedId,
            ActionSelectionGuid,
            WeaponColliderGuid,
            ActionJadeB2Guid,
            ActionJadeB2124Guid,
            ActionRazorRang1Guid,
            ActionRazorRang2Guid,
            RazorRangProjectileGuid,
            RazorRangRuneItemGuid,
            RazorRangRuneItemDataGuid,
        };

        internal static readonly long[] KnownExternalPluginGuids =
        {
            unchecked((long)0xC000543031350001UL), // Necromancy T-015
            unchecked((long)0xC000543032330001UL), // Necromancy T-023
            unchecked((long)0xC000543034390001UL), // Weapons T-049
            unchecked((long)0xC000543035320001UL), // Farming T-052
            unchecked((long)0xC000543035390001UL), // Exotics T-059
            -4611593452416000087L,                 // Arsenal Buckler
        };

        // Motion clip IDs matching manifest.json & .jmotion files.
        internal const string ClipJadeB2 = "jade_b2";
        internal const string ClipJadeB2124 = "jade_b2124";
        internal const string ClipRazorRang1 = "jade_razorrang_1";
        internal const string ClipRazorRang2 = "jade_razorrang_2";

        internal const string DefaultSkinKey = "classic";
        internal const string EmissiveSkinKey = "emissive";
        internal const string WeaponGrantKey = "jade_bo_staff";

        // Shipped QDB templates (public build 22928553, verified).
        internal const long BalanceConfigGuid = 2143217352858790467L;
        internal const long IlariaLevel1StockTable = 924711130397017698L;
        internal const long FallbackTemplateWeaponGuid = 4038138760236720226L;        // divineScimitar
        internal const long FallbackTemplateArmamentGuid = 3619224034813200547L;      // divineScimitar armament
        internal const long FallbackTemplateActionSelectionGuid = 1915619474133158127L; // wakizashis.actions
        internal const long FallbackTemplateColliderGuid = 4300916674396351440L;      // chippedDaggers collider
        internal const long RightBladeColliderIdGuid = 4388869135888560572L;
        internal const long ThrowAxeProjectileTemplateGuid = 986322588293530617L;
        internal const long ThrowAxeViewDataGuid = 972739289946953892L;
        internal const long TemplateMeleeActionGuid = 2105226859076317425L;           // rune_doubleSlash 2H melee action
        internal const long TemplateRuneItemGuid = 2521376681474687373L;              // rune_doubleSlash HeroRuneData

        internal static readonly (string Label, long TableGuid)[] FillmoreStockTables =
        {
            ("Early", 2521497767272842950L),
            ("L1", 2418284848483080240L),
            ("L4", 2314496376026865766L),
            ("L5", 95547329690038630L),
            ("L6", 1358472453313388265L),
        };

        internal static readonly (string Label, long ActivityGuid)[] FillmoreRestockActivities =
        {
            ("Early", 59929708785575250L),
            ("L1", 113447170936162732L),
            ("L2", 3557488696656098190L),
            ("L3", 352965262676778698L),
            ("L4", 649520977185005448L),
            ("L5", 3661398497315161345L),
            ("L6", 133279115703983241L),
        };

        internal static readonly long[] RiposteFinisherConfigGuids =
        {
            1329251254093988863L, // Humanoid
            2304334566342820840L, // Bruiser
        };

        // Verified IL2CPP enum integer values (audited by tools/JadeStaffHookAudit).
        internal const int WeaponClassStraightSword = 1;
        internal const int WeaponClassSpear = 5;
        internal const int WeaponClassHalberd = 10;
        internal const int WeaponClassBoStaff = 11;

        internal const int WeaponTypeSpear = 11;
        internal const int WeaponTypeStaff = 14;
        internal const int WeaponTypeHalberd = 15;
        internal const int WeaponTypeBoStaff = 35;

        internal const int HandTypeTwoHandedMelee = 2;
        internal const int MovesetLabelPolearm = 12;
        internal const int AttrDexterity = 8;
        internal const int AttrStrengthDexterity = 12;

        internal const int ResourceTypeStamina = 1;
        internal const int ResourceTypeFocus = 3;
        internal const int CostModeFlat = 0;

        internal const int ActionCostTypeMeleeAttack = 8;
        internal const int ActionCostTypeSpecial = 11;
        internal const int ActionTypeMelee = 2;
        internal const int ActionTypeSpecial = 8;
        internal const int ActionTypeEverything = -1;
        internal const int ActionArchetypeCombo = 3;
        internal const int ActionArchetypeRanged = 16;

        internal const int DamageSchoolPhysical = 9;
        internal const int DamageVisualSlashLight = 2;
        internal const int DamageVisualSlashHeavy = 3;
        internal const int DamageVisualCrushLight = 4;
        internal const int DamageVisualCrushHeavy = 5;
        internal const int ParryableModeForceParryable = 1;
        internal const int AttackDirectionRightToLeft = 1;

        internal const int CharacterBoneRightHandWeaponSocket = 1000;
        internal const int CharacterBoneLeftHandWeaponSocket = 1003;

        internal const int SectionInterruptibleByAll = 2;
        internal const int SectionInterruptibleByMovement = 3;
        internal const int SectionInterruptibleByAction = 4;
        internal const int SectionInterruptibleByNextAttack = 6;
        internal const int SectionAllowActionQueueing = 10;
        internal const int CurveIdRotateToTargetMultiplier = 3;

        internal const int InputModifierSpecialAttackMask = 0x1 | 0x2 | 0x4 | 0x8;
        internal const int InputModifierSpecial = 0x20000;

        internal const int ProjectileModeLinear = 1;
        internal const int ProjectileCollisionStop = 0;
        internal const int ProjectileCollisionPierce = 1;
        internal const int ProjectileStopReasonExpired = 2;
        internal const int DamageTargetGroupEnemies = 0;
        internal const int ProjectileTargetModeActionTarget = 0;
        internal const int GrantedWeaponRarity = 0; // ItemRarity.White

        // Verified native Quantum struct offsets (asserted at startup by VerifyComponentLayouts).
        internal const int ActionComponentCurrentRequestIdOffset = 0x14;
        internal const int ActionComponentActionCtxOffset = 0x70;
        internal const int ActionRuntimeHoldingInputOffset = 0x14;
        internal const int ActionRuntimeTargetOffset = 0x30;
        internal const int ActionRuntimeTimeOffset = 0x68;
        internal const int FocusComponentAmountOffset = 0x08;
        internal const int FocusComponentMaxAmountOffset = 0x18;
        internal const int PawnControllerRefOffset = 0x00;
        internal const int PlayerControllerPlayerOffset = 0x14;
        internal const int PlayerControllerLockedTargetOffset = 0x40;
        internal const int PlayerControllerSoftLockTargetOffset = 0x48;
        internal const int PlayerControllerCurrentActionInfoOffset = 0x80;
        internal const int ProjectileDamageFlagsOffset = 0x00;
        internal const int ProjectileDamageIdOffset = 0x0C;
        internal const int ProjectileStateOffset = 0x14;
        internal const int ProjectileDataOffset = 0x20;
        internal const int ProjectileFiringWeaponOffset = 0x28;
        internal const int ProjectileInstigatorOffset = 0x30;
        internal const int ProjectileStateTimeOffset = 0x60;
        internal const int ProjectileVelocityOffset = 0xB0;
        internal const int TransformRawPositionOffset = 0x08;
        internal const int WeaponComponentRuneSlotsOffset = 0x08;

        // Gameplay tuning & weapon specs.
        internal const int TargetFramerate = 60;
        internal const long RawFpOne = 65536L;
        internal const int MinDropLevel = 4;
        internal const int BaseItemValue = 165;
        internal const int GrantSettleFrames = 90;
        internal const double MenuHookDelaySeconds = 0.0;

        internal const int DefaultFocusCost = 35;
        internal const int MinFocusCost = 10;
        internal const int MaxFocusCost = 100;
        internal const int HoldMinTicks = 2; // minimum EndOfFrame samples (tick-rate & SpeedScalar agnostic)
        internal const double HoldMinActionSeconds = 0.15; // >= 0.15s continuous ActionCtx.Time hold before branch frame

        // Bo Staff collider bounds (1.95m staff centered at origin -> half-length 0.975m).
        internal const double StaffColliderExtentX = 0.14;
        internal const double StaffColliderExtentY = 0.96;
        internal const double StaffColliderExtentZ = 0.14;
        internal const double StaffColliderOffsetY = 0.0;

        // Razor-Rang 2-phase projectile flight tuning.
        internal const double RazorRangOrbitDurationSeconds = 0.35;
        internal const double RazorRangOrbitRadiusMeters = 1.15;
        internal const double RazorRangChestHeightOffsetMeters = 1.05;
        internal const double RazorRangStraightSpeedMetersPerSec = 24.0;
        internal const double RazorRangMaxLifetimeSeconds = 1.85;
        internal const double RazorRangDamageCompoundingMod = 0.25; // 1.25x weapon damage per hit
        internal const double RazorRangBasePoiseOffset = 18.0;
        internal const double RazorRangSpinDegPerSec = 1260.0;

        // Calibrated 60fps action timing specs (from MK11 Jade telemetry; overridden by loaded .jmotion events when present).
        internal static readonly JadeActionTimingSpec DefaultB2Spec = new(
            ClipId: ClipJadeB2,
            ActionGuid: ActionJadeB2Guid,
            TotalFrames: 113,
            StartupFrames: 12,
            ActiveFrames: 30,
            RecoveryFrames: 71,
            QueueStartFrame: 18,
            NextAttackStartFrame: 42,
            InterruptActionFrame: 46,
            InterruptMoveFrame: 56,
            InterruptAllFrame: 66,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 18,
            FocusCost: 0,
            FallbackRootDeltaZ: 0.84,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(12, 16, 0, -0.25, 10.0, 0.75, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(18, 26, 1, -0.20, 12.0, 0.85, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(30, 39, 2,  0.00, 18.0, 1.10, false, DamageVisualCrushHeavy),
            });

        internal static readonly JadeActionTimingSpec DefaultB2124Spec = new(
            ClipId: ClipJadeB2124,
            ActionGuid: ActionJadeB2124Guid,
            TotalFrames: 174,
            StartupFrames: 30,
            ActiveFrames: 56,
            RecoveryFrames: 88,
            QueueStartFrame: 95,
            NextAttackStartFrame: 106,
            InterruptActionFrame: 106,
            InterruptMoveFrame: 116,
            InterruptAllFrame: 122,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 24,
            FocusCost: 0,
            FallbackRootDeltaZ: 3.05,
            FallbackRootPeakY: 1.01,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(30, 36, 0, -0.15, 14.0, 0.90, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(46, 53, 1,  0.00, 18.0, 1.00, false, DamageVisualCrushHeavy),
                new JadeHitWindowSpec(64, 70, 2,  0.05, 18.0, 1.05, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(81, 86, 3,  0.35, 32.0, 1.45, true,  DamageVisualCrushHeavy),
            });

        internal static readonly JadeActionTimingSpec DefaultRazorRang1Spec = new(
            ClipId: ClipRazorRang1,
            ActionGuid: ActionRazorRang1Guid,
            TotalFrames: 96,
            StartupFrames: 19,
            ActiveFrames: 12,
            RecoveryFrames: 65,
            QueueStartFrame: 36,
            NextAttackStartFrame: 42,
            InterruptActionFrame: 42,
            InterruptMoveFrame: 50,
            InterruptAllFrame: 56,
            ProjectileSpawnFrame: 19,
            HoldBranchFrame: 25,
            StaminaCost: 0,
            FocusCost: DefaultFocusCost,
            FallbackRootDeltaZ: 0.13,
            FallbackRootPeakY: 0.0,
            HitWindows: Array.Empty<JadeHitWindowSpec>());

        internal static readonly JadeActionTimingSpec DefaultRazorRang2Spec = new(
            ClipId: ClipRazorRang2,
            ActionGuid: ActionRazorRang2Guid,
            TotalFrames: 96,
            StartupFrames: 30,
            ActiveFrames: 12,
            RecoveryFrames: 54,
            QueueStartFrame: 48,
            NextAttackStartFrame: 54,
            InterruptActionFrame: 54,
            InterruptMoveFrame: 60,
            InterruptAllFrame: 66,
            ProjectileSpawnFrame: 30,
            HoldBranchFrame: -1,
            StaminaCost: 0,
            FocusCost: DefaultFocusCost,
            FallbackRootDeltaZ: 0.69,
            FallbackRootPeakY: 0.0,
            HitWindows: Array.Empty<JadeHitWindowSpec>());

        // All 21 audited Harmony hook targets (100% UNIQUE RVAs in MethodAddressToToken.db, zero ICF collisions).
        private const string Q = "Il2CppQuantum.";
        private const string F = "Il2CppMoon.Forsaken.";
        private const string D = "Il2CppPhoton.Deterministic.";

        internal static readonly JadeHookSpec[] Hooks =
        {
            new(Q + "SystemSetup", "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { Q + "RuntimeConfig", Q + "SimulationConfig" }, IsDeferred: false),
            new(Q + "InitializeContentSystem", "OnInit", "Void", new[] { Q + "Frame" }, IsDeferred: false),
            new(Q + "EndOfFrameSystem", "Update", "Void", new[] { Q + "Frame" }, IsDeferred: false),
            new(Q + "PlayerSerialization", "LoadHeroFromPlayerSerializedData", "System.Boolean",
                new[] { Q + "Frame", Q + "EntityRef", Q + "CharacterContents" }, IsDeferred: false),
            new("Il2Cpp.HeroItemDataAsset", "GetName", "System.String", Array.Empty<string>(), IsDeferred: true),
            new("Il2Cpp.HeroItemDataAsset", "GetDescription", "System.String", Array.Empty<string>(), IsDeferred: true),
            new(F + "HeroWeaponView", "OnEquip", "Void", Array.Empty<string>(), IsDeferred: false),
            new(F + "HeroWeaponView", "OnUpdate", "Void", new[] { "System.Single" }, IsDeferred: false),
            new(F + "HeroWeaponView", "CleanUp", "Void", Array.Empty<string>(), IsDeferred: false),
            new(F + "Effects.WeaponEnchantmentEffect", "LateUpdateTick", "Void", Array.Empty<string>(), IsDeferred: false),
            new("Il2CppMoon.MoonAnimator", "OnAfterPlayableGraphEvaluated", "Void", new[] { "System.Single" }, IsDeferred: false),
            new("Il2CppMoon.AnimationControl.UpdateAnimations", "Tick", "Void", new[] { "Il2CppMoon.TheLoop.ViewFrame" }, IsDeferred: false),
            new(Q + "ActionData", "GetProjectileData", Q + "ProjectileData",
                new[] { Q + "Frame", Q + "EntityRef", Q + "ActionProjectileEvent" }, IsDeferred: false),
            new(Q + "ProjectileData", "UpdateReleasedProjectile", "Void",
                new[] { Q + "Frame", Q + "EntityRef", D + "FP" }, IsDeferred: false),
            new(Q + "ProjectileData", "ShouldMissileStop", "System.Boolean",
                new[] { Q + "Frame", Q + "EntityRef" }, IsDeferred: false),
            new(F + "ProjectileView", "OnBoundToEntity", "Void", new[] { Q + "Frame", Q + "EntityRef" }, IsDeferred: false),
            new(F + "ProjectileView", "OnProjectileReleased", "Void", Array.Empty<string>(), IsDeferred: false),
            new(F + "ProjectileView", "OnUpdate", "Void",
                new[] { "Il2CppMoon.TheLoop.ViewFrame", Q + "Frame", Q + "EntityRef", "System.Single" }, IsDeferred: false),
            new(F + "ProjectileView", "OnProjectileStopped", "Void", new[] { Q + "ProjectileStopData" }, IsDeferred: false),
            new(F + "ProjectileView", "OnUnboundFromEntity", "Void", Array.Empty<string>(), IsDeferred: false),
            new(F + "ProjectileView", "OnReturnedToPool", "Void", Array.Empty<string>(), IsDeferred: false),
        };

        // ---- Identity & Query Helpers ---------------------------------------------------------

        internal static bool TryGetClipIdForActionGuid(long actionGuid, out string clipId)
        {
            switch (actionGuid)
            {
                case ActionJadeB2Guid:
                    clipId = ClipJadeB2;
                    return true;
                case ActionJadeB2124Guid:
                    clipId = ClipJadeB2124;
                    return true;
                case ActionRazorRang1Guid:
                    clipId = ClipRazorRang1;
                    return true;
                case ActionRazorRang2Guid:
                    clipId = ClipRazorRang2;
                    return true;
                default:
                    clipId = "";
                    return false;
            }
        }

        internal static bool IsJadeStaffWeaponGuid(long guid) => guid == WeaponItemGuid;

        internal static bool IsJadeRazorRangProjectileGuid(long guid) => guid == RazorRangProjectileGuid;

        internal static bool IsJadeRazorRangActionGuid(long guid) =>
            guid == ActionRazorRang1Guid || guid == ActionRazorRang2Guid;

        internal static bool IsJadeCustomActionGuid(long guid) =>
            TryGetClipIdForActionGuid(guid, out _);

        internal static bool IsJadeRuneItemGuid(long guid) => guid == RazorRangRuneItemGuid;

        internal static bool IsManagedItemGuid(long guid) =>
            guid == WeaponItemGuid || guid == RazorRangRuneItemGuid;

        internal static string NormalizeSkinKey(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return DefaultSkinKey;
            return string.Equals(raw.Trim(), EmissiveSkinKey, StringComparison.OrdinalIgnoreCase)
                ? EmissiveSkinKey
                : DefaultSkinKey;
        }

        internal static int ClampFocusCost(int cost) => Math.Clamp(cost, MinFocusCost, MaxFocusCost);

        internal static long FrameToRawFP(int frame) =>
            (long)Math.Round((Math.Max(0, frame) / (double)TargetFramerate) * RawFpOne);

        internal static long SecondsToRawFP(double seconds) =>
            (long)Math.Round(Math.Max(0.0, seconds) * RawFpOne);

        internal static long ValueToRawFP(double value) =>
            (long)Math.Round(value * RawFpOne);

        // ---- Motion Clip Timing Resolution ----------------------------------------------------

        internal static JadeActionTimingSpec ResolveTimingFromClip(JadeMotionClip? clip, JadeActionTimingSpec fallback)
        {
            if (clip == null || clip.FrameCount < 10)
                return fallback;

            int total = clip.FrameCount;
            int queueStart = fallback.QueueStartFrame;
            int nextAtk = fallback.NextAttackStartFrame;
            int cancelAction = fallback.InterruptActionFrame;
            int cancelMove = fallback.InterruptMoveFrame;
            int cancelAll = fallback.InterruptAllFrame;
            int projSpawn = fallback.ProjectileSpawnFrame;
            int holdBranch = fallback.HoldBranchFrame;

            var startsBySub = new Dictionary<int, int>();
            var endsBySub = new Dictionary<int, int>();
            if (clip.Events != null)
            {
                foreach (var ev in clip.Events)
                {
                    if (ev == null) continue;
                    int f = Math.Clamp(ev.Frame, 0, total - 1);
                    switch (ev.Kind)
                    {
                        case JadeMotionEventKind.HitStart:
                            if (!startsBySub.ContainsKey(ev.SubId)) startsBySub[ev.SubId] = f;
                            break;
                        case JadeMotionEventKind.HitEnd:
                            endsBySub[ev.SubId] = Math.Max(f, startsBySub.TryGetValue(ev.SubId, out int s) ? s + 1 : f);
                            break;
                        case JadeMotionEventKind.ComboWindowStart:
                            if (ev.Tag != null && ev.Tag.IndexOf("queue", StringComparison.OrdinalIgnoreCase) >= 0)
                                queueStart = f;
                            else
                                nextAtk = f;
                            break;
                        case JadeMotionEventKind.CancelWindowStart:
                            if (ev.SubId == 2 || string.Equals(ev.Tag, "cancel_all", StringComparison.OrdinalIgnoreCase))
                                cancelAll = f;
                            else
                                cancelAction = f;
                            break;
                        case JadeMotionEventKind.Custom:
                            if (string.Equals(ev.Tag, "seamless_chain_frame", StringComparison.OrdinalIgnoreCase))
                                nextAtk = f;
                            break;
                        case JadeMotionEventKind.ProjectileSpawn:
                        case JadeMotionEventKind.ProjectileRelease:
                            if (projSpawn < 0 || ev.Kind == JadeMotionEventKind.ProjectileSpawn)
                                projSpawn = f;
                            break;
                        case JadeMotionEventKind.HoldBranchCheck:
                            holdBranch = f;
                            break;
                    }
                }
            }

            JadeHitWindowSpec[] hitWindows = fallback.HitWindows;
            if (startsBySub.Count > 0 && fallback.HitWindows.Length > 0)
            {
                bool oneBased = !startsBySub.ContainsKey(0) && startsBySub.ContainsKey(1);
                var updated = new JadeHitWindowSpec[fallback.HitWindows.Length];
                for (int i = 0; i < fallback.HitWindows.Length; ++i)
                {
                    var def = fallback.HitWindows[i];
                    int key = oneBased ? def.SubDamageId + 1 : def.SubDamageId;
                    int s = startsBySub.TryGetValue(key, out int cs) ? cs : def.StartFrame;
                    int e = endsBySub.TryGetValue(key, out int ce) ? ce : def.EndFrame;
                    s = Math.Clamp(s, 1, total - 2);
                    e = Math.Clamp(Math.Max(e, s + 2), s + 1, total - 1);
                    updated[i] = def with { StartFrame = s, EndFrame = e };
                }
                hitWindows = updated;
            }

            int startup = hitWindows.Length > 0
                ? hitWindows[0].StartFrame
                : (projSpawn > 0 ? projSpawn : fallback.StartupFrames);
            int activeEnd = hitWindows.Length > 0
                ? hitWindows[hitWindows.Length - 1].EndFrame
                : (projSpawn > 0 ? Math.Min(total - 1, projSpawn + 12) : startup + fallback.ActiveFrames);

            startup = Math.Clamp(startup, 1, total - 2);
            int active = Math.Clamp(activeEnd - startup, 1, total - startup - 1);
            int recovery = Math.Max(1, total - startup - active);

            nextAtk = Math.Clamp(nextAtk, startup + 1, total - 1);
            cancelAction = Math.Clamp(Math.Max(cancelAction, nextAtk), startup + 1, total - 1);
            cancelMove = Math.Clamp(Math.Max(cancelMove, cancelAction), startup + 1, total - 1);
            cancelAll = Math.Clamp(Math.Max(cancelAll, cancelMove), startup + 1, total - 1);
            queueStart = Math.Clamp(Math.Min(queueStart, nextAtk), 1, total - 1);

            return fallback with
            {
                TotalFrames = total,
                StartupFrames = startup,
                ActiveFrames = active,
                RecoveryFrames = recovery,
                QueueStartFrame = queueStart,
                NextAttackStartFrame = nextAtk,
                InterruptActionFrame = cancelAction,
                InterruptMoveFrame = cancelMove,
                InterruptAllFrame = cancelAll,
                ProjectileSpawnFrame = projSpawn >= 0 ? Math.Clamp(projSpawn, 1, total - 2) : -1,
                HoldBranchFrame = holdBranch >= 0 ? Math.Clamp(holdBranch, 2, total - 2) : -1,
                HitWindows = hitWindows,
            };
        }

        // ---- Pure Managed Hold-to-Chain 2nd Razor-Rang State Machine --------------------------

        internal static RazorRangHoldOutcome StepRazorRangHold(
            RazorRangHoldState state,
            int requestId,
            long currentTimeRaw,
            int branchFrame,
            bool isHoldingInput,
            bool hasEnoughFocusForSecond)
        {
            if (state == null) return RazorRangHoldOutcome.Wait;

            // New execution or Quantum predicted-frame rollback resets per-cast state.
            if (state.RequestId != requestId || currentTimeRaw < state.LastTimeRaw)
            {
                state.RequestId = requestId;
                state.HeldFrames = 0;
                state.FirstHeldTimeRaw = -1;
                state.ReleaseSeen = false;
                state.BranchDecided = false;
            }
            state.LastTimeRaw = currentTimeRaw;

            if (state.BranchDecided)
                return RazorRangHoldOutcome.Wait;

            if (isHoldingInput)
            {
                if (state.FirstHeldTimeRaw < 0)
                    state.FirstHeldTimeRaw = currentTimeRaw;
                ++state.HeldFrames;
            }
            else if (state.HeldFrames > 0 || currentTimeRaw >= FrameToRawFP(3))
            {
                state.ReleaseSeen = true;
            }

            long branchRaw = FrameToRawFP(Math.Max(4, branchFrame));
            if (currentTimeRaw < branchRaw)
                return RazorRangHoldOutcome.Wait;

            state.BranchDecided = true;
            long heldActionTimeRaw = state.FirstHeldTimeRaw >= 0
                ? Math.Max(0L, currentTimeRaw - state.FirstHeldTimeRaw)
                : 0L;
            if (!isHoldingInput ||
                state.ReleaseSeen ||
                state.HeldFrames < HoldMinTicks ||
                heldActionTimeRaw < SecondsToRawFP(HoldMinActionSeconds))
                return RazorRangHoldOutcome.FinishNotHeld;

            if (!hasEnoughFocusForSecond)
                return RazorRangHoldOutcome.FinishInsufficientFocus;

            return RazorRangHoldOutcome.TriggerSecondThrow;
        }

        // ---- Staff Collider Axis Alignment (WeaponColliderData +Y -> staff.jmesh +Z) ----------

        internal static Quat AlignStaffColliderRotation(Quat weaponLocalRotation)
        {
            var q = weaponLocalRotation.Normalized();
            const float s = 0.70710678f; // Rx(+90 deg): maps local +Y (0,1,0) onto local +Z (0,0,1)
            float rx = q.W * s + q.X * s;
            float ry = q.Y * s + q.Z * s;
            float rz = q.Z * s - q.Y * s;
            float rw = q.W * s - q.X * s;
            return new Quat(rx, ry, rz, rw).Normalized();
        }

        // ---- Pure Managed 2-Phase Razor-Rang Flight Solver ------------------------------------

        internal static double ComputeInitialOrbitAngleRad(
            double spawnX, double spawnZ,
            double ownerX, double ownerZ,
            double forwardX, double forwardZ)
        {
            double ox = spawnX - ownerX;
            double oz = spawnZ - ownerZ;
            if (ox * ox + oz * oz > 1e-4)
                return Math.Atan2(oz, ox);
            return Math.Atan2(forwardZ, forwardX) - (Math.PI * 0.5);
        }

        internal static RazorRangFlightStep ComputeRazorRangFlightStep(
            double stateTimeSec,
            double dtSec,
            double orbitDurationSec,
            double orbitRadiusMeters,
            double chestHeightOffsetMeters,
            double straightSpeedMetersPerSec,
            double maxLifetimeSec,
            double orbitStartAngleRad,
            bool alreadyStraight,
            double curX, double curY, double curZ,
            double ownerX, double ownerY, double ownerZ,
            double aimDirX, double aimDirZ)
        {
            if (stateTimeSec >= maxLifetimeSec)
            {
                return new RazorRangFlightStep(
                    RazorRangFlightPhase.Expired, 0.0, 0.0, 0.0,
                    EnteredStraightThisTick: false,
                    ShouldAllowWallStop: true,
                    ShouldExpire: true);
            }

            double safeDt = dtSec > 1e-4 ? dtSec : (1.0 / TargetFramerate);
            double safeOrbitDur = orbitDurationSec > 0.05 ? orbitDurationSec : RazorRangOrbitDurationSeconds;

            if (!alreadyStraight && stateTimeSec < safeOrbitDur)
            {
                double nextTime = Math.Min(stateTimeSec + safeDt, safeOrbitDur);
                double nextAngle = orbitStartAngleRad + (2.0 * Math.PI) * (nextTime / safeOrbitDur);
                double targetX = ownerX + Math.Cos(nextAngle) * orbitRadiusMeters;
                double targetY = ownerY + chestHeightOffsetMeters;
                double targetZ = ownerZ + Math.Sin(nextAngle) * orbitRadiusMeters;

                double vx = (targetX - curX) / safeDt;
                double vy = (targetY - curY) / safeDt;
                double vz = (targetZ - curZ) / safeDt;

                return new RazorRangFlightStep(
                    RazorRangFlightPhase.Orbit, vx, vy, vz,
                    EnteredStraightThisTick: false,
                    ShouldAllowWallStop: false,
                    ShouldExpire: false);
            }

            double len = Math.Sqrt(aimDirX * aimDirX + aimDirZ * aimDirZ);
            double nx = len > 1e-5 ? aimDirX / len : 0.0;
            double nz = len > 1e-5 ? aimDirZ / len : 1.0;

            return new RazorRangFlightStep(
                RazorRangFlightPhase.Straight,
                nx * straightSpeedMetersPerSec,
                0.0,
                nz * straightSpeedMetersPerSec,
                EnteredStraightThisTick: !alreadyStraight,
                ShouldAllowWallStop: true,
                ShouldExpire: false);
        }

        // ---- Grant & Character Policy Helpers -------------------------------------------------

        internal static bool IsTargetCharacter(string? configuredCharacter, string? actualCharacter) =>
            !string.IsNullOrWhiteSpace(configuredCharacter) &&
            !string.IsNullOrWhiteSpace(actualCharacter) &&
            string.Equals(configuredCharacter.Trim(), actualCharacter.Trim(), StringComparison.OrdinalIgnoreCase);

        internal static bool HasGrant(string? grantedCsv, string? character, string itemKey)
        {
            if (string.IsNullOrWhiteSpace(character) || string.IsNullOrWhiteSpace(itemKey)) return false;
            string token = character.Trim() + ":" + itemKey.Trim();
            foreach (string entry in (grantedCsv ?? "").Split(','))
            {
                if (string.Equals(entry.Trim(), token, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        internal static string AddGrant(string? grantedCsv, string character, string itemKey)
        {
            if (HasGrant(grantedCsv, character, itemKey)) return grantedCsv ?? "";
            string token = character.Trim() + ":" + itemKey.Trim();
            return string.IsNullOrWhiteSpace(grantedCsv) ? token : grantedCsv.Trim() + "," + token;
        }

        internal static bool ShouldAddBoStaffRiposteFinisher(int[] existingClasses) =>
            existingClasses != null &&
            !existingClasses.Contains(WeaponClassBoStaff) &&
            (existingClasses.Contains(WeaponClassHalberd) ||
             existingClasses.Contains(WeaponClassSpear) ||
             existingClasses.Contains(WeaponClassStraightSword));
    }
}
