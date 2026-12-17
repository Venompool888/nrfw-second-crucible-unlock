#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace NRFWJadeStaff
{
    internal sealed record JadeHookSpec(string Type, string Method, string Return, string[] Args, bool IsDeferred);

    internal enum JadeHitPart { Staff, RightFoot, LeftFoot }

    internal sealed record JadeStudioTracks(
        int Start, int[] CueFrames, JadeSteeringWindowSpec[] Steering,
        WeaponPose6DoF[] RightFoot, WeaponPose6DoF[] LeftFoot, bool UseComboCadence = false);

    internal sealed record JadeHitWindowSpec(
        int StartFrame,
        int EndFrame,
        int SubDamageId,
        double DamageCompoundingMod,
        double BasePoiseOffset,
        double KickbackMulti,
        bool KnockDown,
        int DamageVisualType,
        JadeHitPart Part = JadeHitPart.Staff);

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
        JadeHitWindowSpec[] HitWindows,
        JadeStudioTracks? Studio = null,
        int EarlyDodgeCancelFrame = -1);

    internal readonly record struct JadeDefaultMovementSpec(
        double RootMotionScale,
        double RootMotionCrossfadeDuration,
        bool DisableOptimalDistance,
        double OptimalDistanceToTarget,
        bool UseLinearRootMotionStretch,
        double RotateToTargetAngularVelocity,
        double DirectionControlAngularVelocity);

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

    internal sealed record JadeTimeScaleRegionSpec(
        int StartFrame,
        int EndFrame,
        double BaseLine,
        int EaseIn = 0,
        int EaseInFrames = 2,
        int EaseOut = 0,
        int EaseOutFrames = 2);

    internal sealed record JadeSteeringWindowSpec(
        int StartFrame,
        int EndFrame,
        double PeakMultiplier);

    internal sealed record JadeSturdyWindowSpec(
        int StartFrame,
        int EndFrame,
        double PowerArmour);

    internal enum RazorRangEligibility { Invalid, Close, Range, Angle, Height, Normal, Ledge }

    internal readonly record struct RazorRangSoftLockCandidate(
        ulong EntityRaw,
        double X,
        double Z,
        double Y = double.NaN)
    {
        internal bool WithinAutoHeight(double x, double groundY, double z)
        {
            double dx = X - x, dz = Z - z;
            return Math.Abs(Y - groundY) <= 1.25 + 0.85 * Math.Sqrt(dx * dx + dz * dz);
        }

        // The ordinary surface band also rejects a nearby enemy on an upper
        // ledge. Only relax it upwards, inside the original forward cone.
        internal RazorRangEligibility Assess(double x, double z, double bx, double bz,
            double range, double minDot, double? groundY, out double distance, out double dot, bool checkFacing = true)
        {
            double dx = X - x, dz = Z - z;
            distance = Math.Sqrt(dx * dx + dz * dz);
            dot = 0;
            if (EntityRaw == 0 || !double.IsFinite(distance)) return RazorRangEligibility.Invalid;
            if (distance < .2) return RazorRangEligibility.Close;
            if (distance > range) return RazorRangEligibility.Range;
            dot = (dx * bx + dz * bz) / distance;
            if (!double.IsFinite(dot) || (checkFacing && dot < minDot)) return RazorRangEligibility.Angle;
            if (!groundY.HasValue) return RazorRangEligibility.Normal;
            double rise = Y - groundY.Value;
            if (distance * distance + rise * rise > JadeStaffPolicy.RazorRangFlightReach * JadeStaffPolicy.RazorRangFlightReach)
                return RazorRangEligibility.Range;
            if (WithinAutoHeight(x, groundY.Value, z)) return RazorRangEligibility.Normal;
            // Only add a fallback for a single nearby ledge. Budget the lift
            // during the orbit and the steepest outbound pitch before the lip.
            double lift = JadeStaffPolicy.RazorRangLift(rise, distance + JadeStaffPolicy.RazorRangOrbitRadiusMeters);
            return rise > 0 && rise <= 6 && rise <= lift + .8 * distance * JadeStaffPolicy.RazorRangMaxGrade
                ? RazorRangEligibility.Ledge : RazorRangEligibility.Height;
        }
    }

    internal sealed record JadeMoveFeelSpec(
        double CombatSpeedScale,
        double ShockwaveScaler,
        int SoundStrength,
        bool IsChargedAttack,
        int ActionArchetype,
        bool UseWeaponCollider = true,
        JadeTimeScaleRegionSpec[]? TimeScaleRegions = null,
        JadeSteeringWindowSpec[]? SteeringWindows = null,
        JadeSturdyWindowSpec? SturdyWindow = null);

    internal sealed record JadeRuneDescriptor(
        int SlotIndex,
        long RuneItemGuid,
        long RuneItemDataGuid,
        long ActionGuid,
        string ClipId,
        string IconVfxKey,
        string NameZh,
        string NameEn,
        string DescZh,
        string DescEn,
        int DefaultFocusCost);

    internal enum JadeChargeHoldOutcome
    {
        Wait = 0,
        BeginCharge = 1,
        KeepNormalAttack = 2,
    }

    internal sealed class JadeChargeHoldState
    {
        public int RequestId;
        public int HeldTicks;
        public long FirstHeldTimeRaw = -1;
        public bool ReleaseSeen;
        public bool BranchDecided;
        public long LastTimeRaw;
    }

    internal readonly record struct JadeBranchOrigin(long Action, int Request, ulong Weapon)
    {
        internal bool Matches(long action, int request, ulong mainhand) =>
            action == Action && request == Request && mainhand != 0 && Weapon == mainhand;

        internal bool CanPrepare(long next) => next switch
        {
            JadeStaffPolicy.ActionChargeHoldGuid => JadeStaffPolicy.SupportsChargeHold(Action),
            JadeStaffPolicy.ActionChargeEarlyGuid or JadeStaffPolicy.ActionChargeD2Guid =>
                Action == JadeStaffPolicy.ActionChargeHoldGuid,
            _ => false,
        };

        internal static bool Started(long desired, int result, long current, int request) =>
            result > 0 && desired == current && request == result;
    }

    // Per hero, per execution. Decide before calling Execute so a rejected or
    // re-entrant request can never generate a second strike.
    internal sealed class JadeFollowUp
    {
        private long _action;
        private int _request;
        private bool _issued;
        private JadeBranchOrigin _owner;

        internal static JadeFollowUp ForCharge(int request, ulong staff) => new()
        {
            _owner = new JadeBranchOrigin(JadeStaffPolicy.ActionChargeHoldGuid, request, staff),
        };

        internal bool OwnsCharge(int request, ulong actionWeapon, ulong mainhand)
        {
            if (actionWeapon == mainhand && _owner.Matches(JadeStaffPolicy.ActionChargeHoldGuid, request, mainhand))
                return true;
            _owner = default;
            return false;
        }

        internal long Decide(long action, int request, long timeRaw, bool held, int stateIndex)
        {
            if (_action != action || _request != request)
            {
                _action = action;
                _request = request;
                _issued = false;
            }
            if (_issued) return 0;
            long next = 0;
            if (action == JadeStaffPolicy.ActionChargeHoldGuid)
            {
                if (timeRaw >= JadeStaffPolicy.FrameToRawFP(JadeStaffPolicy.ChargeFullFrame))
                    next = JadeStaffPolicy.ActionChargeD2Guid;
                else if (!held)
                    next = JadeStaffPolicy.ActionChargeEarlyGuid;
            }
            else if (action == JadeStaffPolicy.ActionParryGuid && stateIndex == JadeStaffPolicy.ParrySuccessState)
                next = JadeStaffPolicy.ActionRiposteGuid;
            _issued = next != 0;
            return next;
        }
    }

    // Pure managed policy, constants, timing specs, hold-chain state machine, and 2-phase boomerang flight solver.
    // Zero Unity/IL2CPP dependencies so offline tests and PE audits compile this file alone.
    internal static class JadeStaffPolicy
    {
        internal const string PluginName = "NRFW Jade Staff";
        internal const string Version = "0.1.2-t207.6";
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

        internal const long ActionJadeB1Guid = unchecked((long)((GuidSubspaceBase + 0x0019UL) | 0xC000000000000000UL));
        internal const long ActionJadeB2Guid = unchecked((long)((GuidSubspaceBase + 0x0011UL) | 0xC000000000000000UL));
        internal const long ActionJadeB2124Guid = unchecked((long)((GuidSubspaceBase + 0x0012UL) | 0xC000000000000000UL));
        internal const long ActionRunShadowKickGuid = unchecked((long)((GuidSubspaceBase + 0x0013UL) | 0xC000000000000000UL));
        internal const long ActionRollTripGuid = unchecked((long)((GuidSubspaceBase + 0x0014UL) | 0xC000000000000000UL));
        internal const long ActionQuickstepStrikeGuid = unchecked((long)((GuidSubspaceBase + 0x0015UL) | 0xC000000000000000UL));
        internal const long ActionChargeD2Guid = unchecked((long)((GuidSubspaceBase + 0x0016UL) | 0xC000000000000000UL));
        internal const long ActionPlungeSlamGuid = unchecked((long)((GuidSubspaceBase + 0x0017UL) | 0xC000000000000000UL));
        internal const long ActionParryGuid = unchecked((long)((GuidSubspaceBase + 0x0018UL) | 0xC000000000000000UL));

        internal const long ActionChargeHoldGuid = unchecked((long)((GuidSubspaceBase + 0x001AUL) | 0xC000000000000000UL));
        internal const long ActionChargeEarlyGuid = unchecked((long)((GuidSubspaceBase + 0x001BUL) | 0xC000000000000000UL));
        internal const long ActionRiposteGuid = unchecked((long)((GuidSubspaceBase + 0x001CUL) | 0xC000000000000000UL));
        internal const long ActionRunFlowerGuid = unchecked((long)((GuidSubspaceBase + 0x001DUL) | 0xC000000000000000UL));
        internal const long ActionJadeB2124KicksGuid = unchecked((long)((GuidSubspaceBase + 0x001EUL) | 0xC000000000000000UL));

        internal const long ActionRazorRang1Guid = unchecked((long)((GuidSubspaceBase + 0x0021UL) | 0xC000000000000000UL));
        internal const long ActionRazorRang2Guid = unchecked((long)((GuidSubspaceBase + 0x0022UL) | 0xC000000000000000UL));
        internal const long RazorRangProjectileGuid = unchecked((long)((GuidSubspaceBase + 0x0023UL) | 0xC000000000000000UL));
        internal const long ActionRuneSpinningBoGuid = unchecked((long)((GuidSubspaceBase + 0x0024UL) | 0xC000000000000000UL));
        internal const long ActionRuneStaffSlamGuid = unchecked((long)((GuidSubspaceBase + 0x0025UL) | 0xC000000000000000UL));
        internal const long RazorRangSecondProjectileGuid = unchecked((long)((GuidSubspaceBase + 0x0026UL) | 0xC000000000000000UL));

        internal const long RazorRangRuneItemGuid = unchecked((long)((GuidSubspaceBase + 0x0031UL) | 0xC000000000000000UL));
        internal const long RazorRangRuneItemDataGuid = unchecked((long)((GuidSubspaceBase + 0x0032UL) | 0x8000000000000000UL));
        internal const long RuneSpinningBoItemGuid = unchecked((long)((GuidSubspaceBase + 0x0033UL) | 0xC000000000000000UL));
        internal const long RuneSpinningBoItemDataGuid = unchecked((long)((GuidSubspaceBase + 0x0034UL) | 0x8000000000000000UL));
        internal const long RuneStaffSlamItemGuid = unchecked((long)((GuidSubspaceBase + 0x0035UL) | 0xC000000000000000UL));
        internal const long RuneStaffSlamItemDataGuid = unchecked((long)((GuidSubspaceBase + 0x0036UL) | 0x8000000000000000UL));

        internal static readonly long[] AllCustomActionGuids =
        {
            ActionJadeB1Guid,
            ActionJadeB2Guid,
            ActionJadeB2124Guid,
            ActionJadeB2124KicksGuid,
            ActionRunShadowKickGuid,
            ActionRunFlowerGuid,
            ActionRollTripGuid,
            ActionQuickstepStrikeGuid,
            ActionChargeD2Guid,
            ActionPlungeSlamGuid,
            ActionParryGuid,
            ActionChargeHoldGuid,
            ActionChargeEarlyGuid,
            ActionRiposteGuid,
            ActionRazorRang1Guid,
            ActionRazorRang2Guid,
            ActionRuneSpinningBoGuid,
            ActionRuneStaffSlamGuid,
        };

        internal static readonly long[] AllCustomRuneItemGuids =
        {
            RazorRangRuneItemGuid,
            RuneSpinningBoItemGuid,
            RuneStaffSlamItemGuid,
        };

        internal static readonly long[] AllCustomDynamicGuids =
        {
            WeaponItemGuid,
            WeaponItemDataGuid,
            ArmamentGuid,
            SelectionSeedId,
            ActionSelectionGuid,
            WeaponColliderGuid,
            ActionJadeB1Guid,
            ActionJadeB2Guid,
            ActionJadeB2124Guid,
            ActionJadeB2124KicksGuid,
            ActionRunShadowKickGuid,
            ActionRunFlowerGuid,
            ActionRollTripGuid,
            ActionQuickstepStrikeGuid,
            ActionChargeD2Guid,
            ActionPlungeSlamGuid,
            ActionParryGuid,
            ActionChargeHoldGuid,
            ActionChargeEarlyGuid,
            ActionRiposteGuid,
            ActionRazorRang1Guid,
            ActionRazorRang2Guid,
            RazorRangProjectileGuid,
            RazorRangSecondProjectileGuid,
            ActionRuneSpinningBoGuid,
            ActionRuneStaffSlamGuid,
            RazorRangRuneItemGuid,
            RazorRangRuneItemDataGuid,
            RuneSpinningBoItemGuid,
            RuneSpinningBoItemDataGuid,
            RuneStaffSlamItemGuid,
            RuneStaffSlamItemDataGuid,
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

        // Motion keys for external takes and runtime cuts. Plunge and rune 3 share the same motion.
        internal const string ClipJadeB1 = "jade_b1";
        internal const string ClipJadeB2 = "jade_b2";
        internal const string ClipJadeB2124 = "jade_b2124";
        internal const string ClipJadeB2124Kicks = "jade_b2124_kicks";
        internal const string ClipRazorRang1 = "jade_razorrang_1";
        internal const string ClipRazorRang2 = "jade_razorrang_2";
        internal const string ClipRunShadowKick = "jade_run_shadow_kick";
        internal const string ClipRunFlower = "jade_run_flower";
        internal const string ClipRollTrip = "jade_roll_trip";
        internal const string ClipQuickstepStrike = "jade_quickstep_strike";
        internal const string ClipChargeD2 = "jade_charge_d2";
        internal const string ClipChargeHold = "jade_charge_hold";
        internal const string ClipParry = "jade_db4";
        internal const string ClipRiposte = "jade_db4_counter";
        internal const string ClipSpinningBo = "jade_spinning_bo";
        internal const string ClipStaffSlam = "jade_staff_slam";
        internal const string ClipPlungeSlam = ClipStaffSlam;

        // Additional rune icon keys in manifest.json VfxTextures (backward-compatible with AssetFormat.cs).
        internal const string IconKeyRazorRang = "icon_razor_rang";
        internal const string IconKeySpinningBo = "icon_spinning_bo";
        internal const string IconKeyStaffSlam = "icon_staff_slam";

        internal const string DefaultSkinKey = "classic";
        internal const string EmissiveSkinKey = "emissive";
        internal const string WeaponGrantKey = "jade_bo_staff";
        internal const string DefaultStarterGrant = "*";

        // Shipped QDB templates (public build 22928553, verified).
        internal const long BalanceConfigGuid = 2143217352858790467L;
        internal const long IlariaLevel1StockTable = 924711130397017698L;
        internal const long FallbackTemplateWeaponGuid = 4038138760236720226L;        // divineScimitar
        internal const long FallbackTemplateArmamentGuid = 3619224034813200547L;      // divineScimitar armament
        internal const long FallbackTemplateActionSelectionGuid = 1915619474133158127L; // wakizashis.actions
        internal const long FallbackTemplateColliderGuid = 4300916674396351440L;      // chippedDaggers collider
        internal const long RightBladeColliderIdGuid = 4388869135888560572L;
        // The run and fallback tracks retain their original secondary slot.
        internal const long FootColliderIdGuid = 2411375789850285290L;
        internal const long VaultFootColliderIdGuid = 1731633911635451282L; // weaponColliderFoot, both sides
        internal static bool IsFootCollider(long id) => id is FootColliderIdGuid or VaultFootColliderIdGuid;
        // Third native QDB WeaponColliderID ("extendedBlade") used for per-hit thrust-tip collider overrides.
        internal const long ThrustTipColliderIdGuid = 623318829370360859L;
        internal const long ThrowAxeProjectileTemplateGuid = 986322588293530617L;
        internal const long ThrowAxeViewDataGuid = 972739289946953892L;
        internal const long TemplateMeleeActionGuid = 2105226859076317425L;           // rune_doubleSlash 2H melee action
        internal const long TemplateParryActionGuid = 2429117898545971080L;           // shipped ParryActionData
        internal const long TemplateRuneItemGuid = 2521376681474687373L;              // rune_doubleSlash HeroRuneData
        internal const long SeismicCrushCascadeGuid = 4114976018804110809L;           // shipped seismicCrush ground shockwave cascade
        internal const double SeismicCrushForwardOffsetMeters = 1.15;
        internal const int SeismicCrushSpawnFrame = 18;
        internal const int SeismicCrushUnspawnFrame = 30;

        // Shipped Golden (Type=3) enchantments disjoint from TownEconomyPolicy.UnreferencedEnchantSpecs.
        // Runtime registration validates EnchantmentData.Type == Golden && (ItemTypes & Weapon) != 0 before attaching.
        internal static readonly long[] PreferredUniqueEnchantmentGuids =
        {
            4126704300374748556L, // runStaminaCostRemoved (vanilla Gold/Weapon, referenced by bleedersDelight)
            4352250772589094353L, // damageIncreasedAtFullHealth (Gold)
            1780272192943354246L, // dealDamageOnParry (Gold)
            2318817657582959080L, // staminaRefillOnParry (Gold)
            678290240872653236L,  // gainFocusOnParry (Gold)
            2382215682306832277L, // movementSpeedIncreased (Gold)
        };
        internal const int MaxUniqueEnchantments = 3;
        internal const int StaticRuneSlotCount = 3;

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

        internal const int ActionCostTypeUnspecified = 0;
        internal const int ActionCostTypeMeleeAttack = 8;
        internal const int ActionCostTypeSpecial = 11;

        internal static int ResolveActionCostType(bool isSpecial, int staminaCost, int focusCost) =>
            isSpecial ? ActionCostTypeSpecial
            : (staminaCost <= 0 && focusCost <= 0 ? ActionCostTypeUnspecified : ActionCostTypeMeleeAttack);
        internal const int ActionTypeMelee = 2;
        internal const int ActionTypeSpecial = 8;
        internal const int ActionTypeDodge = 16;
        internal const int ActionTypeQuickDodge = 32;
        internal const int ActionTypeDodgeCancelMask = ActionTypeDodge | ActionTypeQuickDodge;
        internal const int ActionTypeEverything = -1;
        internal const int ActionArchetypeAoE = 1;
        internal const int ActionArchetypeCombo = 3;
        internal const int ActionArchetypePowerStrike = 4;
        internal const int ActionArchetypeKnockdown = 5;
        internal const int ActionArchetypeGapCloser = 7;
        internal const int ActionArchetypeUtility = 14;
        internal const int ActionArchetypeRanged = 16;

        internal const int ArmamentActionTypeSpecials = 0;
        internal const int ArmamentActionTypeNormalCombos = 1;
        internal const int ArmamentActionTypeRunCombos = 2;
        internal const int ArmamentActionTypeQuickstepCombos = 3;
        internal const int ArmamentActionTypeRollCombos = 4;
        internal const int ArmamentActionTypePlungeAttacks = 6;
        internal const int ArmamentActionTypeParries = 7;

        internal const int DamageSchoolPhysical = 9;
        internal const int DamageVisualSlashLight = 2;
        internal const int DamageVisualSlashHeavy = 3;
        internal const int DamageVisualCrushLight = 4;
        internal const int DamageVisualCrushHeavy = 5;
        internal const int ParryableModeForceParryable = 1;
        internal const int AttackDirectionRightToLeft = 1;
        internal const int WeaponColliderTypeSphere = 1;

        internal const int CharacterBoneRightHandWeaponSocket = 1000;
        internal const int CharacterBoneLeftHandWeaponSocket = 1003;

        internal const int SectionInterruptibleByAll = 2;
        internal const int SectionInterruptibleByMovement = 3;
        internal const int SectionInterruptibleByAction = 4;
        internal const int SectionInterruptibleByNextAttack = 6;
        internal const int SectionAllowActionQueueing = 10;
        internal const int SectionAllowNormalAttack = 11;
        internal const int SectionAllowChargeAttack = 12;
        internal const int SectionParryWindow = 13;
        internal const int ParrySuccessState = 1; // Forced by ParryActionData.ResolveDamage on the defender.
        internal const int ParrySuccessBufferFrames = 12;
        internal const int SectionImpact = 14;
        internal const int SectionWindup = 27;
        internal const int SectionImmunitySturdy = 45;
        internal const int CurveIdRotateToTargetMultiplier = 3;
        internal const int FPEasingLinear = 0;
        internal const int FPEasingInOutSine = 3;
        internal const int FPEasingOutQuad = 5;

        internal const int InputModifierSpecialAttackMask = 0x1 | 0x2 | 0x4 | 0x8;
        internal const int InputModifierSpecial = 0x20000;

        internal const int ProjectileModeLinear = 1;
        internal const int ProjectileCollisionStop = 0;
        internal const int ProjectileCollisionPierce = 1;
        internal const int ProjectileStopReasonExpired = 2;
        internal const int DamageTargetGroupEnemies = 0;
        internal const int ProjectileTargetModeActionTarget = 0;
        internal const int ItemRarityGold = 3;
        internal const int GrantedWeaponRarity = ItemRarityGold; // Golden Unique Weapon
        internal const int EnchantmentTypeGolden = 3;
        internal const int EnchantableItemTypeWeapon = 2;

        // Verified native Quantum struct offsets (asserted at startup by VerifyComponentLayouts).
        internal const int ActionComponentCurrentRequestIdOffset = 0x14;
        internal const int ActionComponentActionCtxOffset = 0x70;
        internal const int ActionRuntimeStateIndexOffset = 0x0C;
        internal const int ActionRuntimeHoldingInputOffset = 0x14;
        internal const int ActionRuntimeIsChargeAttackOffset = 0x18;
        internal const int ActionRuntimeTargetHitOffset = 0x1C;
        internal const int ActionRuntimeSpeedScalarOffset = 0x50;
        internal const int ControllerRadiusOffset = 0x40;
        internal const int ActionRuntimeTargetOffset = 0x30;
        internal const int ActionRuntimeWeaponOffset = 0x38;
        internal const int ActionRuntimeTimeOffset = 0x68;
        internal const int FocusComponentAmountOffset = 0x08;
        internal const int FocusComponentMaxAmountOffset = 0x18;
        internal const int PawnControllerRefOffset = 0x00;
        internal const int PlayerControllerPlayerOffset = 0x14;
        internal const int PlayerControllerLockedTargetOffset = 0x40;
        internal const int PlayerControllerSoftLockTargetOffset = 0x48;
        internal const int PlayerControllerCurrentActionInfoOffset = 0x80;
        internal const int PlayerControllerQueuedPluginIndexOffset = 0x0C;
        internal const int PlayerControllerPluginInstanceDataOffset = 0xA0;
        internal const int PluginInstanceDataMainhandOffset = 0xD0;
        internal const int MainhandHeroAttackTypeOffset = 0x00;
        internal const int MainhandAttackTypeOffset = 0x08;
        internal const int MainhandShouldUpdateComboOffset = 0x10;
        internal const int MainhandWasAttackReleasedOffset = 0x14;
        internal const int ComboComponentCurrentLengthOffset = 0x00;
        internal const int ProjectileDamageFlagsOffset = 0x00;
        internal const int ProjectileDamageIdOffset = 0x0C;
        internal const int ProjectileStateOffset = 0x14;
        internal const int ProjectileDataOffset = 0x20;
        internal const int ProjectileDisableHomingOffset = 0x18;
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
        internal const int BaseItemValue = 420; // Golden Unique Weapon value
        internal const int GrantSettleFrames = 45; // ~0.75s in 60Hz world (arrives within 1s of world entry)
        internal const double MenuHookDelaySeconds = 0.0;

        internal const int DefaultFocusCost = 30;
        internal const int DefaultRazorRang2FocusCost = 25; // Hold-to-chain 2nd throw (30 + 25 = 55 total)
        internal const int DefaultSpinningBoFocusCost = 40;
        internal const int DefaultStaffSlamFocusCost = 50;
        internal const int MinFocusCost = 10;
        internal const int MaxFocusCost = 100;
        internal const int HoldMinTicks = 2; // minimum EndOfFrame samples (tick-rate & SpeedScalar agnostic)
        internal const double HoldMinActionSeconds = 0.15; // >= 0.15s continuous ActionCtx.Time hold before Razor-Rang branch
        internal const int ChargeHoldBranchFrame = 11; // Before the first light contact.
        internal const int ChargeFullFrame = 36; // Additional 0.60 s on the hold action's clock.
        internal const double ChargeHoldMinActionSeconds = 0.15; // Measured on the action clock. Studio B1 and B2 use their own pacing.
        internal const double ChargeWindupBaseTimeScale = 0.78; // Legacy non-Studio windup only (~235 ms to F11).
        internal const double ChargeWindupMaxTimeScale = 0.85; // cap non-Studio f0..f11 windup <= 0.85x even at max attack_speed_scale
        internal const double ChargeWindupMinTimeScale = 0.70;
        internal const double StudioB1WindupBaseTimeScale = 1.15; // ~159ms wall-clock to F11 (immune to 60-110ms taps, crisp opener)
        internal const double StudioB1WindupMaxTimeScale = 1.25; // ~147ms wall-clock floor even with high AttackSpeed gear
        internal const double StudioB1WindupMinTimeScale = 0.85;
        internal const bool DefaultIncludeB1Opener = false;
        internal const int ChargeD2IncrementalStaminaCost = 12; // B1(12)+12=24 or B2(14)+12=26 total stamina
        internal const double NormalComboStaminaRecoveryFreezeSeconds = 0.12; // Scimitar parity (0.10s) vs inherited 0.30s
        internal const double ColliderExtendToOwnerRadiusMultiplier = 0.75; // Exact QDB Scimitar/chippedDaggers value
        internal const double DefaultCombatSpeedScale = 1.25;
        internal const double MinCombatSpeedScale = 0.70;
        internal const double MaxCombatSpeedScale = 1.75;
        internal const float DefaultAudioVolume = 0.85f;
        internal const bool DefaultEnableCustomWwiseAudio = true;
        internal const double GoldUniqueDamageBonusMultiplier = 1.12;
        internal const double BoStaffBalanceRepairRatioThreshold = 0.95;

        // Halberd-calibrated Bo Staff collider bounds (2.88m staff centered at origin -> half-length 1.44m, OBB ExtentY=1.42m),
        // widened XZ thickness (0.26m) to prevent fast low-sweep discrete-tick tunneling, plus Sphere foot radius (Gauntlet parity).
        internal const double StaffColliderExtentX = 0.26;
        internal const double StaffColliderExtentY = 1.42;
        internal const double StaffColliderExtentZ = 0.26;
        internal const double StaffColliderOffsetY = 0.0;
        internal const double FootColliderRadius = 0.45;
        internal const double VaultFootColliderRadius = 0.50;

        // Razor-Rang 2-phase projectile flight tuning (Buckler-parity height, OutQuad ramp, 38 m/s launch, soft-lock assist).
        internal const double RazorRangSpawnForwardOffsetMeters = 0.42; // safe chest-front spawn (prevents wall clip)
        internal const double RazorRangOrbitRampSeconds = 0.10; // OutQuad 0.42m -> 1.12m radius expansion
        internal const double RazorRangOrbitDurationSeconds = 0.35; // aligned to RR1 f19-40 / RR2 f30-51 @ 1.00x
        internal const double RazorRangOrbitRadiusMeters = 1.12;
        internal static double RazorRangLift(double rise, double range) => Math.Min(2.15, rise * 3.5 / (range + 4.2));
        internal const double RazorRangMaxGrade = 4;
        internal const double RazorRangChestHeightOffsetMeters = 0.78; // Buckler EnemyAimHeightMeters parity (hits short/staggered foes)
        internal const double RazorRangMaxOrbitSpeedMetersPerSec = 36.0; // prevents velocity spikes if hero dashes/rolls
        internal const double RazorRangStraightSpeedMetersPerSec = 38.0; // 0.65s straight leg -> ~24.7m range
        internal const double RazorRangMaxLifetimeSeconds = 1.00; // 0.35s orbit + 0.65s straight
        internal const double RazorRangFlightReach =
            (RazorRangMaxLifetimeSeconds - RazorRangOrbitDurationSeconds) * RazorRangStraightSpeedMetersPerSec;
        internal const double RazorRangDamageCompoundingMod = -0.22; // 0.78x weapon damage per hit (1.56x close, 3.12x 4-hit chain)
        internal const double RazorRangBasePoiseOffset = 16.0;
        internal const double RazorRangSpinDegPerSec = 1800.0;
        internal const double RazorRangSoftLockRadiusMeters = 9.5;
        internal const double RazorRangSoftLockMinDot = 0.866; // cos(30 deg) forward cone
        internal const double RazorRangSoftLockMaxCorrectionDeg = 18.0;

        // Calibrated 60fps trimmed action timing specs (aligned to Moon Studios tailored .jmotion clips; overridden by loaded clip events).
        // The standalone B1 retains its full recovery. Queued B2 takes over on the return stroke.
        internal static readonly JadeActionTimingSpec DefaultB1Spec = new(
            ClipId: ClipJadeB1, ActionGuid: ActionJadeB1Guid,
            TotalFrames: 87, StartupFrames: 14, ActiveFrames: 6, RecoveryFrames: 67,
            QueueStartFrame: 2, NextAttackStartFrame: 29,
            InterruptActionFrame: 30, InterruptMoveFrame: 34, InterruptAllFrame: 40,
            ProjectileSpawnFrame: -1, HoldBranchFrame: -1,
            StaminaCost: 12, FocusCost: 0, FallbackRootDeltaZ: 0.54, FallbackRootPeakY: 0,
            HitWindows: new[] { new JadeHitWindowSpec(14, 20, 0, -0.12, 15, 0.60, false, DamageVisualCrushLight) },
            EarlyDodgeCancelFrame: 21);

        internal static bool SupportsChargeHold(long action) => action == ActionJadeB1Guid || action == ActionJadeB2Guid;

        internal static bool IsNormalComboActionGuid(long action) =>
            action is ActionJadeB1Guid or ActionJadeB2Guid or ActionJadeB2124Guid or ActionJadeB2124KicksGuid;

        // Clamp backward root motion by default ONLY on normal combo stages (eliminates B2 -0.100m & B2124 -0.526m backsteps).
        // Never touches 187F running kick, ChargeHold, Parry, or RazorRang.
        internal static bool DefaultClampBackwardRm(long action) => IsNormalComboActionGuid(action);

        // Smooth Hermite extra forward lunge across Startup+Active ONLY on normal combo stages so clamped
        // windup plateaus (B2 F0..13, Spin F0..22) and short B1 steps advance tightly without recovery drift.
        internal static double DefaultExtraForwardMeters(long actionGuid) => actionGuid switch
        {
            ActionJadeB1Guid => 0.35,
            ActionJadeB2Guid => 0.40,
            ActionJadeB2124Guid => 0.45,
            ActionJadeB2124KicksGuid => 0.55,
            ActionQuickstepStrikeGuid => 1.10,
            ActionRollTripGuid => 0.55,
            _ => 0.0,
        };

        // Bible-aligned Movement defaults: high startup snap turn paired with Curve 3 lock-off during hits,
        // official OptDist tiers (0.50m mobility, 0.60-0.70m normal combo, 1.00m plunge), and zero linear stretch.
        internal static bool TryGetDefaultMovementSpec(long actionGuid, out JadeDefaultMovementSpec spec)
        {
            switch (actionGuid)
            {
                case ActionJadeB1Guid:
                    spec = new(1.45, 0.10, false, 0.70, false, 960.0, 300.0);
                    return true;
                case ActionJadeB2Guid:
                    spec = new(1.40, 0.10, false, 0.65, false, 1080.0, 300.0);
                    return true;
                case ActionJadeB2124Guid:
                    spec = new(1.35, 0.10, false, 0.65, false, 900.0, 270.0);
                    return true;
                case ActionJadeB2124KicksGuid:
                    spec = new(1.35, 0.10, false, 0.30, false, 1080.0, 270.0);
                    return true;
                case ActionRollTripGuid:
                    spec = new(1.30, 0.10, false, 0.50, false, 720.0, 270.0);
                    return true;
                case ActionQuickstepStrikeGuid:
                    spec = new(1.55, 0.08, false, 0.50, false, 900.0, 270.0);
                    return true;
                case ActionRunShadowKickGuid:
                    spec = new(1.35, 0.08, false, 0.50, false, 720.0, 240.0);
                    return true;
                case ActionChargeD2Guid:
                case ActionChargeEarlyGuid:
                    spec = new(1.15, 0.10, false, 0.70, false, 900.0, 240.0);
                    return true;
                case ActionRiposteGuid:
                    spec = new(1.10, 0.08, false, 0.60, false, 900.0, 240.0);
                    return true;
                case ActionPlungeSlamGuid:
                    spec = new(1.00, 0.10, false, 1.00, false, 360.0, 180.0);
                    return true;
                default:
                    spec = default;
                    return false;
            }
        }

        internal static long[] NormalComboActions(bool hasB1, bool hasKicks = false) => hasB1
            ? (hasKicks
                ? new[] { ActionJadeB1Guid, ActionJadeB2Guid, ActionJadeB2124Guid, ActionJadeB2124KicksGuid }
                : new[] { ActionJadeB1Guid, ActionJadeB2Guid, ActionJadeB2124Guid })
            : (hasKicks
                ? new[] { ActionJadeB2Guid, ActionJadeB2124Guid, ActionJadeB2124KicksGuid }
                : new[] { ActionJadeB2Guid, ActionJadeB2124Guid });

        internal static bool TryResolveB1(JadeMotionClip? clip, JadeMotionClip? b2, out JadeActionTimingSpec spec)
        {
            spec = DefaultB1Spec;
            if (clip == null || b2 == null || clip.ClipId != ClipJadeB1 || b2.ClipId != ClipJadeB2 ||
                clip.FrameRate != 60f || clip.FrameCount < 41 || !clip.HasWeaponTrack || !clip.HasRootMotion ||
                !clip.BoneNames.SequenceEqual(b2.BoneNames, StringComparer.Ordinal))
                return false;

            var resolved = ResolveTimingFromClip(clip, spec);
            var hit = resolved.HitWindows[0];
            if (hit.StartFrame <= ChargeHoldBranchFrame || hit.EndFrame >= resolved.NextAttackStartFrame ||
                resolved.QueueStartFrame >= resolved.NextAttackStartFrame)
                return false;
            for (int f = hit.StartFrame; f <= hit.EndFrame; f++)
                if (!clip.WeaponTrack[f].Visible) return false;

            spec = resolved;
            return true;
        }

        internal static readonly JadeActionTimingSpec DefaultB2Spec = new(
            ClipId: ClipJadeB2,
            ActionGuid: ActionJadeB2Guid,
            TotalFrames: 96,
            StartupFrames: 12,
            ActiveFrames: 30,
            RecoveryFrames: 54,
            QueueStartFrame: 2,
            NextAttackStartFrame: 42,
            InterruptActionFrame: 43,
            InterruptMoveFrame: 49,
            InterruptAllFrame: 56,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 14,
            FocusCost: 0,
            FallbackRootDeltaZ: 0.84,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(12, 16, 0, -0.42, 10.0, 0.35, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(18, 26, 1, -0.40, 13.0, 0.42, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(30, 39, 2, -0.10, 22.0, 0.55, false, DamageVisualCrushHeavy),
            },
            EarlyDodgeCancelFrame: 27);

        internal static readonly JadeActionTimingSpec DefaultB2124Spec = new(
            ClipId: ClipJadeB2124,
            ActionGuid: ActionJadeB2124Guid,
            TotalFrames: 136,
            StartupFrames: 30,
            ActiveFrames: 56,
            RecoveryFrames: 50,
            QueueStartFrame: 2,
            NextAttackStartFrame: 96,
            InterruptActionFrame: 96,
            InterruptMoveFrame: 102,
            InterruptAllFrame: 108,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 18,
            FocusCost: 0,
            FallbackRootDeltaZ: 3.05,
            FallbackRootPeakY: 1.01,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(30, 36, 0, -0.45, 14.0, 0.38, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(46, 53, 1, -0.38, 18.0, 0.42, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(64, 70, 2, -0.32, 20.0, 0.45, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(81, 86, 3,  0.15, 38.0, 1.45, true,  DamageVisualCrushHeavy),
            },
            EarlyDodgeCancelFrame: 71);

        // Stage 4 of the 254F Studio normal combo (2nd sweep + pole-vault rightFoot + leftFoot knockdown finisher, F167..254).
        internal static readonly JadeActionTimingSpec DefaultB2124KicksSpec = new(
            ClipId: ClipJadeB2124Kicks,
            ActionGuid: ActionJadeB2124KicksGuid,
            TotalFrames: 87,
            StartupFrames: 9,
            ActiveFrames: 48,
            RecoveryFrames: 30,
            QueueStartFrame: 2,
            NextAttackStartFrame: 57,
            InterruptActionFrame: 58,
            InterruptMoveFrame: 74,
            InterruptAllFrame: 78,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 10,
            FocusCost: 0,
            FallbackRootDeltaZ: 1.50,
            FallbackRootPeakY: 0.95,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(9,  23, 0, -0.32, 20.0, 0.35, false, DamageVisualCrushHeavy, JadeHitPart.Staff),
                new JadeHitWindowSpec(30, 39, 1, -0.55, 20.0, 0.35, false, DamageVisualCrushLight, JadeHitPart.RightFoot),
                new JadeHitWindowSpec(44, 56, 2, -0.30, 38.0, 1.45, true,  DamageVisualCrushHeavy, JadeHitPart.LeftFoot),
            },
            EarlyDodgeCancelFrame: 57);

        internal static readonly JadeActionTimingSpec DefaultRazorRang1Spec = new(
            ClipId: ClipRazorRang1,
            ActionGuid: ActionRazorRang1Guid,
            TotalFrames: 72,
            StartupFrames: 19,
            ActiveFrames: 12,
            RecoveryFrames: 41,
            QueueStartFrame: 38,
            NextAttackStartFrame: 43,
            InterruptActionFrame: 43,
            InterruptMoveFrame: 48,
            InterruptAllFrame: 54,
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
            TotalFrames: 72,
            StartupFrames: 30,
            ActiveFrames: 12,
            RecoveryFrames: 30,
            QueueStartFrame: 48,
            NextAttackStartFrame: 54,
            InterruptActionFrame: 54,
            InterruptMoveFrame: 59,
            InterruptAllFrame: 64,
            ProjectileSpawnFrame: 30,
            HoldBranchFrame: -1,
            StaminaCost: 0,
            FocusCost: DefaultRazorRang2FocusCost,
            FallbackRootDeltaZ: 0.69,
            FallbackRootPeakY: 0.0,
            HitWindows: Array.Empty<JadeHitWindowSpec>());

        internal static readonly JadeActionTimingSpec DefaultRunShadowKickSpec = new(
            ClipId: ClipRunShadowKick,
            ActionGuid: ActionRunShadowKickGuid,
            TotalFrames: 74,
            StartupFrames: 11,
            ActiveFrames: 15,
            RecoveryFrames: 48,
            QueueStartFrame: 28,
            NextAttackStartFrame: 32,
            InterruptActionFrame: 38,
            InterruptMoveFrame: 46,
            InterruptAllFrame: 52,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 20,
            FocusCost: 0,
            FallbackRootDeltaZ: 2.84,
            FallbackRootPeakY: 0.30,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(11, 26, 0, 0.10, 32.0, 1.50, true, DamageVisualCrushHeavy),
            });

        internal static readonly JadeActionTimingSpec DefaultRollTripSpec = new(
            ClipId: ClipRollTrip,
            ActionGuid: ActionRollTripGuid,
            TotalFrames: 68,
            StartupFrames: 11,
            ActiveFrames: 17,
            RecoveryFrames: 40,
            QueueStartFrame: 28,
            NextAttackStartFrame: 32,
            InterruptActionFrame: 38,
            InterruptMoveFrame: 46,
            InterruptAllFrame: 52,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 16,
            FocusCost: 0,
            FallbackRootDeltaZ: 0.11,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(11, 17, 0, -0.35, 16.0, 0.95, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(22, 28, 1, -0.05, 26.0, 1.30, true,  DamageVisualCrushHeavy),
            });

        internal static readonly JadeActionTimingSpec DefaultQuickstepStrikeSpec = new(
            ClipId: ClipQuickstepStrike,
            ActionGuid: ActionQuickstepStrikeGuid,
            TotalFrames: 60,
            StartupFrames: 11,
            ActiveFrames: 7,
            RecoveryFrames: 42,
            QueueStartFrame: 16,
            NextAttackStartFrame: 22,
            InterruptActionFrame: 28,
            InterruptMoveFrame: 36,
            InterruptAllFrame: 42,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 14,
            FocusCost: 0,
            FallbackRootDeltaZ: 0.54,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(11, 18, 0, -0.05, 20.0, 1.05, false, DamageVisualCrushLight),
            });

        // A non-damaging preparation, with a buffer after the release deadline so a
        // coarse tick can still branch. Stamina is paid here, once, on entering the hold.
        internal static readonly JadeActionTimingSpec ChargeHoldSpec = new(
            ClipChargeHold, ActionChargeHoldGuid, 54, 52, 1, 1, 53, 53, 53, 53, 53,
            -1, -1, ChargeD2IncrementalStaminaCost, 0, 0, 0, Array.Empty<JadeHitWindowSpec>());

        internal static readonly JadeActionTimingSpec DefaultChargeD2Spec = new(
            ClipId: ClipChargeD2,
            ActionGuid: ActionChargeD2Guid,
            TotalFrames: 40,
            StartupFrames: 7,
            ActiveFrames: 5,
            RecoveryFrames: 28,
            QueueStartFrame: 18,
            NextAttackStartFrame: 21,
            InterruptActionFrame: 27,
            InterruptMoveFrame: 40,
            InterruptAllFrame: 40,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 0, // already paid on entry to the hold
            FocusCost: 0,
            FallbackRootDeltaZ: 0.26,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(7, 12, 0, 0.65, 52.0, 1.65, true, DamageVisualCrushHeavy),
            });

        internal static readonly JadeActionTimingSpec ChargeEarlySpec = DefaultChargeD2Spec with
        {
            ActionGuid = ActionChargeEarlyGuid,
            HitWindows = new[] { new JadeHitWindowSpec(7, 12, 0, 0.25, 32, 1.20, false, DamageVisualCrushHeavy) },
        };

        internal static readonly JadeActionTimingSpec RiposteSpec = new(
            ClipRiposte, ActionRiposteGuid, 54, 8, 6, 40, 16, 20, 26, 32, 38,
            -1, -1, 0, 0, 0.40, 0, new[] { new JadeHitWindowSpec(8, 14, 0, 0.30, 28, 1.1, false, DamageVisualCrushHeavy) });

        internal static readonly JadeActionTimingSpec DefaultPlungeSlamSpec = new(
            ClipId: ClipPlungeSlam,
            ActionGuid: ActionPlungeSlamGuid,
            TotalFrames: 76,
            StartupFrames: 15,
            ActiveFrames: 10,
            RecoveryFrames: 51,
            QueueStartFrame: 30,
            NextAttackStartFrame: 34,
            InterruptActionFrame: 42,
            InterruptMoveFrame: 50,
            InterruptAllFrame: 56,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 24,
            FocusCost: 0,
            FallbackRootDeltaZ: 0.05,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(15, 25, 0, 0.50, 42.0, 1.55, true, DamageVisualCrushHeavy),
            });

        internal static readonly JadeActionTimingSpec DefaultParrySpec = new(
            ClipId: ClipParry,
            ActionGuid: ActionParryGuid,
            TotalFrames: 84,
            StartupFrames: 6,
            ActiveFrames: 12,
            RecoveryFrames: 66,
            QueueStartFrame: 22,
            NextAttackStartFrame: 28,
            InterruptActionFrame: 34,
            InterruptMoveFrame: 42,
            InterruptAllFrame: 50,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 12,
            FocusCost: 0,
            FallbackRootDeltaZ: 0.0,
            FallbackRootPeakY: 0.0,
            HitWindows: Array.Empty<JadeHitWindowSpec>());

        internal static readonly JadeActionTimingSpec DefaultSpinningBoSpec = new(
            ClipId: ClipSpinningBo,
            ActionGuid: ActionRuneSpinningBoGuid,
            TotalFrames: 86,
            StartupFrames: 8,
            ActiveFrames: 44,
            RecoveryFrames: 34,
            QueueStartFrame: 52,
            NextAttackStartFrame: 58,
            InterruptActionFrame: 58,
            InterruptMoveFrame: 63,
            InterruptAllFrame: 68,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 0,
            FocusCost: DefaultSpinningBoFocusCost,
            FallbackRootDeltaZ: 1.52,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(8,  15, 0, -0.52, 10.0, 0.75, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(18, 26, 1, -0.50, 12.0, 0.80, false, DamageVisualCrushLight),
                new JadeHitWindowSpec(29, 37, 2, -0.45, 14.0, 0.90, false, DamageVisualCrushHeavy),
                new JadeHitWindowSpec(40, 52, 3, -0.08, 30.0, 1.40, true,  DamageVisualCrushHeavy),
            });

        internal static readonly JadeActionTimingSpec DefaultStaffSlamSpec = new(
            ClipId: ClipStaffSlam,
            ActionGuid: ActionRuneStaffSlamGuid,
            TotalFrames: 76,
            StartupFrames: 15,
            ActiveFrames: 12,
            RecoveryFrames: 49,
            QueueStartFrame: 28,
            NextAttackStartFrame: 35,
            InterruptActionFrame: 35,
            InterruptMoveFrame: 42,
            InterruptAllFrame: 48,
            ProjectileSpawnFrame: -1,
            HoldBranchFrame: -1,
            StaminaCost: 0,
            FocusCost: DefaultStaffSlamFocusCost,
            FallbackRootDeltaZ: 0.05,
            FallbackRootPeakY: 0.0,
            HitWindows: new[]
            {
                new JadeHitWindowSpec(15, 25, 0,  0.30, 36.0, 1.35, false, DamageVisualCrushHeavy),
                new JadeHitWindowSpec(18, 27, 1, -0.30, 24.0, 1.75, true,  DamageVisualCrushHeavy),
            });

        internal const string RazorRangDescriptionZh = "掷出三刃翡翠飞镖绕身一周，沿地势飞出，略向前方敌人偏转并穿透。锁定高处敌人时，飞镖会在绕身途中抬升。按住额外消耗专注，连投第二镖沿弧线追敌。两镖均可被闪避。";
        internal const string RazorRangDescriptionEn = "Throw a piercing glaive that circles you once, follows the terrain and veers slightly toward enemies. Lock on to a foe above to start climbing mid-orbit. Hold to spend more Focus and send a second glaive curving after a target. Both can be dodged.";

        internal static readonly JadeRuneDescriptor[] AllRuneDescriptors =
        {
            new(
                SlotIndex: 0,
                RuneItemGuid: RazorRangRuneItemGuid,
                RuneItemDataGuid: RazorRangRuneItemDataGuid,
                ActionGuid: ActionRazorRang1Guid,
                ClipId: ClipRazorRang1,
                IconVfxKey: IconKeyRazorRang,
                NameZh: "翡翠回旋刃",
                NameEn: "Razor-Rang",
                DescZh: RazorRangDescriptionZh,
                DescEn: RazorRangDescriptionEn,
                DefaultFocusCost: DefaultFocusCost),
            new(
                SlotIndex: 1,
                RuneItemGuid: RuneSpinningBoItemGuid,
                RuneItemDataGuid: RuneSpinningBoItemDataGuid,
                ActionGuid: ActionRuneSpinningBoGuid,
                ClipId: ClipSpinningBo,
                IconVfxKey: IconKeySpinningBo,
                NameZh: "翡翠棍花",
                NameEn: "Emerald Spinning Bo",
                DescZh: "高速舞动长棍形成翡翠风车连击，对前方敌人倾泻多段高削韧打击并以重击收尾。",
                DescEn: "Whirl the Edenian Bo Staff in a rapid high-stagger barrage that batters enemies and finishes with a heavy knockdown blow.",
                DefaultFocusCost: DefaultSpinningBoFocusCost),
            new(
                SlotIndex: 2,
                RuneItemGuid: RuneStaffSlamItemGuid,
                RuneItemDataGuid: RuneStaffSlamItemDataGuid,
                ActionGuid: ActionRuneStaffSlamGuid,
                ClipId: ClipStaffSlam,
                IconVfxKey: IconKeyStaffSlam,
                NameZh: "伊甸震地",
                NameEn: "Edenian Staff Slam",
                DescZh: "高举长棍全力砸击地面，爆发强劲削韧与击倒冲击波，击溃前方敌阵。",
                DescEn: "Crush the ground with the Edenian Bo Staff, unleashing a devastating poise-breaking shockwave that knocks down foes.",
                DefaultFocusCost: DefaultStaffSlamFocusCost),
        };

        // All 22 audited Harmony hook targets (100% UNIQUE RVAs in MethodAddressToToken.db, zero ICF collisions).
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
            new(Q + "MovementSystem", "PerFormMoveHorizontal", "Void",
                new[] { Q + "Frame", Q + "MovementData", D + "FP", Q + "MovementComponent*",
                    Q + "CharacterControllerComponent*", D + "FPVector3", Q + "CharacterData",
                    Q + "PhysicsComponent*", Q + "EntityRef" }, IsDeferred: false),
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
                case ActionJadeB1Guid:
                    clipId = ClipJadeB1;
                    return true;
                case ActionJadeB2Guid:
                    clipId = ClipJadeB2;
                    return true;
                case ActionJadeB2124Guid:
                    clipId = ClipJadeB2124;
                    return true;
                case ActionJadeB2124KicksGuid:
                    clipId = ClipJadeB2124Kicks;
                    return true;
                case ActionRunShadowKickGuid:
                    clipId = ClipRunShadowKick;
                    return true;
                case ActionRunFlowerGuid:
                    clipId = ClipRunFlower;
                    return true;
                case ActionRollTripGuid:
                    clipId = ClipRollTrip;
                    return true;
                case ActionQuickstepStrikeGuid:
                    clipId = ClipQuickstepStrike;
                    return true;
                case ActionChargeHoldGuid:
                    clipId = ClipChargeHold;
                    return true;
                case ActionRiposteGuid:
                    clipId = ClipRiposte;
                    return true;
                case ActionChargeEarlyGuid:
                case ActionChargeD2Guid:
                    clipId = ClipChargeD2;
                    return true;
                case ActionPlungeSlamGuid:
                    clipId = ClipPlungeSlam;
                    return true;
                case ActionParryGuid:
                    clipId = ClipParry;
                    return true;
                case ActionRazorRang1Guid:
                    clipId = ClipRazorRang1;
                    return true;
                case ActionRazorRang2Guid:
                    clipId = ClipRazorRang2;
                    return true;
                case ActionRuneSpinningBoGuid:
                    clipId = ClipSpinningBo;
                    return true;
                case ActionRuneStaffSlamGuid:
                    clipId = ClipStaffSlam;
                    return true;
                default:
                    clipId = "";
                    return false;
            }
        }

        internal static string GetUniqueActionAssetPath(long actionGuid, string clipId) => actionGuid switch
        {
            ActionPlungeSlamGuid => "NRFW/JadeStaff/Action_jade_plunge_slam",
            ActionRuneStaffSlamGuid => "NRFW/JadeStaff/Action_jade_rune_staff_slam",
            ActionChargeEarlyGuid => "NRFW/JadeStaff/Action_jade_charge_early",
            ActionParryGuid => "NRFW/JadeStaff/Action_jade_parry",
            _ => "NRFW/JadeStaff/Action_" + (string.IsNullOrWhiteSpace(clipId)
                ? unchecked((ulong)actionGuid).ToString("X16")
                : clipId),
        };

        internal static bool TryGetRuneDescriptor(long runeItemGuid, out JadeRuneDescriptor descriptor)
        {
            for (int i = 0; i < AllRuneDescriptors.Length; ++i)
            {
                if (AllRuneDescriptors[i].RuneItemGuid == runeItemGuid)
                {
                    descriptor = AllRuneDescriptors[i];
                    return true;
                }
            }
            descriptor = AllRuneDescriptors[0];
            return false;
        }

        internal static JadeMoveFeelSpec GetMoveFeelSpec(long actionGuid) => actionGuid switch
        {
            // High-contrast Moon Studios nonlinear pacing (slow anticipation -> explosive strike -> 2f heavy follow-through -> snappy recovery)
            // plus multi-peak steering windows and SectionImmunitySturdy(45) hyper-armor specs (#118).
            ActionJadeB1Guid => new(
                1.25, 1.0, 2, IsChargedAttack: false, ActionArchetypeCombo,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, ChargeHoldBranchFrame, ChargeWindupBaseTimeScale, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(12, 19, 1.08, FPEasingOutQuad, 2, FPEasingOutQuad, 2),
                    new JadeTimeScaleRegionSpec(20, 39, 1.28, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(40, 87, 1.48, FPEasingOutQuad, 3, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 13, 1.25),
                    new JadeSteeringWindowSpec(14, 21, 0.70),
                    new JadeSteeringWindowSpec(22, 29, 0.85),
                }),
            ActionJadeB2Guid => new(
                1.38, 1.05, 2, IsChargedAttack: false, ActionArchetypeCombo,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, ChargeHoldBranchFrame, ChargeWindupBaseTimeScale, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(12, 37, 1.48, FPEasingOutQuad, 2, FPEasingOutQuad, 2),
                    new JadeTimeScaleRegionSpec(38, 39, 1.02, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(40, 55, 1.22, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(56, 96, 1.42, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 12, 1.25),
                    new JadeSteeringWindowSpec(13, 29, 0.85),
                    new JadeSteeringWindowSpec(30, 42, 0.80),
                }),
            ActionJadeB2124Guid => new(
                1.36, 1.30, 3, IsChargedAttack: false, ActionArchetypeCombo,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 29, 0.88, FPEasingOutQuad, 4, FPEasingOutQuad, 4),
                    new JadeTimeScaleRegionSpec(30, 74, 1.50, FPEasingInOutSine, 3, FPEasingInOutSine, 3),
                    new JadeTimeScaleRegionSpec(75, 84, 1.20, FPEasingInOutSine, 3, FPEasingInOutSine, 3),
                    new JadeTimeScaleRegionSpec(85, 86, 0.98, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(87, 136, 1.44, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 29, 1.20),
                    new JadeSteeringWindowSpec(30, 54, 0.85),
                    new JadeSteeringWindowSpec(55, 72, 0.85),
                    new JadeSteeringWindowSpec(73, 90, 0.65),
                }),
            ActionJadeB2124KicksGuid => new(
                1.30, 1.35, 3, IsChargedAttack: false, ActionArchetypeCombo,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 24, 1.45, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(24, 30, 1.30, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(30, 44, 1.35, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(44, 57, 1.25, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(57, 87, 1.35, FPEasingLinear, 0, FPEasingInOutSine, 6),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 8, 1.25),
                    new JadeSteeringWindowSpec(9, 40, 1.05),
                    new JadeSteeringWindowSpec(41, 57, 0.85),
                }),
            ActionChargeHoldGuid => new(1, 0, 0, false, ActionArchetypeUtility, UseWeaponCollider: false),
            ActionRiposteGuid => new(1.30, 1.0, 3, false, ActionArchetypeCombo,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 8, 1.30),
                    new JadeTimeScaleRegionSpec(8, 14, 1.10),
                    new JadeTimeScaleRegionSpec(14, 54, 1.45),
                },
                SteeringWindows: new[] { new JadeSteeringWindowSpec(0, 7, 1.35) }),
            ActionChargeEarlyGuid or ActionChargeD2Guid => new(
                1.32, 1.50, 4, IsChargedAttack: true, ActionArchetypePowerStrike,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 7, 1.25, FPEasingOutQuad, 2, FPEasingOutQuad, 2),
                    new JadeTimeScaleRegionSpec(7, 12, 1.00, FPEasingInOutSine, 1, FPEasingInOutSine, 1),
                    new JadeTimeScaleRegionSpec(12, 40, 1.28, FPEasingOutQuad, 4, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 5, 1.15),
                    new JadeSteeringWindowSpec(6, 9, 0.35),
                }),
            ActionRunFlowerGuid => new(
                1.0, 1.15, 3, IsChargedAttack: false, ActionArchetypeCombo,
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 4, 0.35),
                    new JadeSteeringWindowSpec(39, 52, 0.55),
                    new JadeSteeringWindowSpec(71, 82, 0.45),
                }),
            ActionRunShadowKickGuid => new(
                1.36, 1.25, 3, IsChargedAttack: false, ActionArchetypeGapCloser,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 10, 0.92, FPEasingOutQuad, 3, FPEasingOutQuad, 3),
                    new JadeTimeScaleRegionSpec(11, 24, 1.46, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(25, 26, 1.02, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(27, 74, 1.45, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 7, 1.05),
                    new JadeSteeringWindowSpec(8, 12, 0.35),
                }),
            ActionRollTripGuid => new(
                1.34, 1.15, 2, IsChargedAttack: false, ActionArchetypeKnockdown,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 10, 0.90, FPEasingOutQuad, 3, FPEasingOutQuad, 3),
                    new JadeTimeScaleRegionSpec(11, 26, 1.44, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(27, 28, 0.98, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(29, 68, 1.44, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 9, 1.15),
                    new JadeSteeringWindowSpec(18, 21, 0.80),
                }),
            ActionQuickstepStrikeGuid => new(
                1.38, 1.00, 2, IsChargedAttack: false, ActionArchetypeCombo,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 10, 0.92, FPEasingOutQuad, 2, FPEasingOutQuad, 2),
                    new JadeTimeScaleRegionSpec(11, 16, 1.52, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(17, 18, 1.05, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(19, 60, 1.48, FPEasingOutQuad, 4, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 8, 1.35),
                    new JadeSteeringWindowSpec(9, 12, 0.40),
                }),
            ActionParryGuid => new(
                1.18, 1.00, 2, IsChargedAttack: false, ActionArchetypeUtility,
                UseWeaponCollider: false,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 5, 1.25, FPEasingOutQuad, 2, FPEasingOutQuad, 2),
                    new JadeTimeScaleRegionSpec(6, 18, 1.00, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(19, 40, 1.18, FPEasingInOutSine, 4, FPEasingInOutSine, 4),
                    new JadeTimeScaleRegionSpec(41, 84, 1.38, FPEasingOutQuad, 6, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 5, 1.00),
                    new JadeSteeringWindowSpec(6, 12, 0.35),
                }),
            ActionRuneSpinningBoGuid => new(
                1.40, 1.25, 3, IsChargedAttack: false, ActionArchetypeCombo,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 7, 0.90, FPEasingOutQuad, 2, FPEasingOutQuad, 2),
                    new JadeTimeScaleRegionSpec(8, 50, 1.55, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(51, 52, 1.03, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(53, 86, 1.46, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 7, 1.00),
                    new JadeSteeringWindowSpec(16, 17, 0.60),
                    new JadeSteeringWindowSpec(27, 28, 0.60),
                    new JadeSteeringWindowSpec(38, 39, 0.75),
                },
                SturdyWindow: new JadeSturdyWindowSpec(10, 43, 15.0)),
            ActionRuneStaffSlamGuid => new(
                1.30, 1.65, 4, IsChargedAttack: false, ActionArchetypeAoE,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 14, 0.80, FPEasingOutQuad, 3, FPEasingOutQuad, 3),
                    new JadeTimeScaleRegionSpec(15, 23, 1.48, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(24, 25, 0.92, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(26, 76, 1.40, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 10, 0.95),
                    new JadeSteeringWindowSpec(11, 14, 0.30),
                },
                SturdyWindow: new JadeSturdyWindowSpec(10, 23, 30.0)),
            ActionPlungeSlamGuid => new(
                1.30, 1.45, 4, IsChargedAttack: false, ActionArchetypeAoE,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 14, 0.82, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(15, 23, 1.52, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(24, 25, 0.92, FPEasingInOutSine, 2, FPEasingInOutSine, 2),
                    new JadeTimeScaleRegionSpec(26, 76, 1.38, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 8, 0.45),
                    new JadeSteeringWindowSpec(9, 12, 0.20),
                }),
            ActionRazorRang1Guid => new(
                1.18, 1.00, 2, IsChargedAttack: false, ActionArchetypeRanged,
                UseWeaponCollider: false,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 18, 0.86, FPEasingOutQuad, 3, FPEasingOutQuad, 3),
                    new JadeTimeScaleRegionSpec(19, 40, 1.00, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(41, 72, 1.40, FPEasingOutQuad, 5, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 16, 1.10),
                    new JadeSteeringWindowSpec(17, 19, 0.45),
                    new JadeSteeringWindowSpec(35, 39, 0.35),
                }),
            ActionRazorRang2Guid => new(
                1.18, 1.05, 2, IsChargedAttack: false, ActionArchetypeRanged,
                UseWeaponCollider: false,
                TimeScaleRegions: new[]
                {
                    new JadeTimeScaleRegionSpec(0, 29, 0.84, FPEasingOutQuad, 4, FPEasingOutQuad, 4),
                    new JadeTimeScaleRegionSpec(30, 51, 1.00, FPEasingLinear, 0, FPEasingLinear, 0),
                    new JadeTimeScaleRegionSpec(52, 72, 1.44, FPEasingOutQuad, 4, FPEasingLinear, 0),
                },
                SteeringWindows: new[]
                {
                    new JadeSteeringWindowSpec(0, 23, 1.05),
                    new JadeSteeringWindowSpec(24, 29, 0.50),
                    new JadeSteeringWindowSpec(46, 50, 0.35),
                }),
            _ => new(DefaultCombatSpeedScale, 1.00, 2, IsChargedAttack: false, ActionArchetypeCombo),
        };

        // Verified against ActionSystem.UpdateActionLayerAction (RVA 0x5B98A20) & ResolveSegmentedActionDeltaTime
        // (RVA 0x5B997C0) + 425/425 shipped TimeScaleRegions actions in quantumDatabase.bin:
        // when ActionData.Segments.Count > 0, ActionSystem replaces dt*ActionData.TimeScale() with segment-retiming dt,
        // completely bypassing ActionCtx.SpeedScalar / TimeScaleRegions. Actions using TimeScaleRegions MUST clear Segments.
        internal static bool ShouldClearSegmentsForTimeScaleRegions(JadeTimeScaleRegionSpec[]? resolvedRegions) =>
            resolvedRegions != null && resolvedRegions.Length > 0;

        internal static JadeTimeScaleRegionSpec[] ResolveTimeScaleRegions(
            JadeActionTimingSpec spec,
            JadeMoveFeelSpec feel,
            double globalMultiplier = 1.0)
        {
            if (spec.ActionGuid == ActionChargeHoldGuid)
                return new[] { new JadeTimeScaleRegionSpec(0, spec.TotalFrames, 1, FPEasingLinear, 0, FPEasingLinear, 0) };
            double clampedMult = Math.Clamp(globalMultiplier, 0.75, 1.50);
            int totalFrames = Math.Max(1, spec.TotalFrames);
            // Studio already includes the authored retime. Supply only the user's multiplier here.
            // The shared timeline writer applies the matching combo cadence once, after any speed overrides.
            if (spec.Studio != null)
                return new[] { new JadeTimeScaleRegionSpec(0, totalFrames, clampedMult, FPEasingLinear, 0, FPEasingLinear, 0) };
            if (feel.TimeScaleRegions != null && feel.TimeScaleRegions.Length > 0)
            {
                var scaled = new JadeTimeScaleRegionSpec[feel.TimeScaleRegions.Length];
                for (int i = 0; i < feel.TimeScaleRegions.Length; ++i)
                {
                    var r = feel.TimeScaleRegions[i];
                    bool isChargeWindup = SupportsChargeHold(spec.ActionGuid) &&
                                            r.StartFrame == 0 &&
                                            r.EndFrame <= ChargeHoldBranchFrame;
                    bool isLockedOrbitWindow = (spec.ActionGuid == ActionRazorRang1Guid && r.StartFrame == 19 && r.EndFrame == 40) ||
                                               (spec.ActionGuid == ActionRazorRang2Guid && r.StartFrame == 30 && r.EndFrame == 51);
                    bool isLockedParryWindow = spec.ActionGuid == ActionParryGuid && r.StartFrame == 6 && r.EndFrame == 18;

                    double minScale = isChargeWindup ? ChargeWindupMinTimeScale : MinCombatSpeedScale;
                    double maxScale = isChargeWindup ? ChargeWindupMaxTimeScale : MaxCombatSpeedScale;
                    double resolvedBase = (isLockedOrbitWindow || isLockedParryWindow)
                        ? 1.00
                        : Math.Clamp(r.BaseLine * clampedMult, minScale, maxScale);

                    int endFrame = i == feel.TimeScaleRegions.Length - 1
                        ? totalFrames
                        : Math.Min(r.EndFrame, totalFrames);
                    scaled[i] = r with
                    {
                        EndFrame = Math.Max(r.StartFrame + 1, endFrame),
                        BaseLine = resolvedBase,
                    };
                }
                return scaled;
            }

            double baseScale = Math.Clamp(feel.CombatSpeedScale * clampedMult, MinCombatSpeedScale, MaxCombatSpeedScale);
            if (Math.Abs(baseScale - 1.0) < 0.01)
                return Array.Empty<JadeTimeScaleRegionSpec>();

            return new[]
            {
                new JadeTimeScaleRegionSpec(
                    StartFrame: 0,
                    EndFrame: Math.Max(1, spec.TotalFrames),
                    BaseLine: baseScale,
                    EaseIn: FPEasingLinear,
                    EaseInFrames: 0,
                    EaseOut: FPEasingLinear,
                    EaseOutFrames: 0),
            };
        }

        internal static (int Frame, double Value)[] BuildMultiPeakSteeringKeys(
            JadeSteeringWindowSpec[]? windows,
            int totalFrames,
            int startupFrames)
        {
            int maxF = Math.Max(2, totalFrames);
            if (windows == null || windows.Length == 0)
            {
                int mid = Math.Clamp(startupFrames, 1, maxF - 1);
                return new[]
                {
                    (0, 1.15),
                    (mid, 0.85),
                    (maxF, 0.0),
                };
            }

            var points = new SortedDictionary<int, double>();
            void SetPoint(int frame, double val)
            {
                int f = Math.Clamp(frame, 0, maxF);
                if (!points.TryGetValue(f, out double existing) || val > existing)
                    points[f] = val;
            }

            SetPoint(0, 0.0);
            SetPoint(maxF, 0.0);

            for (int i = 0; i < windows.Length; ++i)
            {
                var w = windows[i];
                int s = Math.Clamp(w.StartFrame, 0, maxF - 1);
                int e = Math.Clamp(w.EndFrame, s, maxF);
                double v = Math.Clamp(w.PeakMultiplier, 0.0, 2.0);
                if (s > 0 && !points.ContainsKey(s - 1))
                    points[s - 1] = 0.0;
                SetPoint(s, v);
                if (e > s)
                    SetPoint(e, v);
                if (e + 1 <= maxF && !points.ContainsKey(e + 1))
                    points[e + 1] = 0.0;
            }

            // Ensure valleys strictly between consecutive non-adjacent windows drop back to 0.0.
            for (int i = 0; i < windows.Length; ++i)
            {
                int e = Math.Clamp(windows[i].EndFrame, 0, maxF);
                int nextS = i + 1 < windows.Length ? Math.Clamp(windows[i + 1].StartFrame, 0, maxF) : maxF + 1;
                if (e + 1 < nextS && e + 1 <= maxF)
                    points[e + 1] = 0.0;
                if (nextS <= maxF && nextS - 1 > e)
                    points[nextS - 1] = 0.0;
            }

            var result = new (int Frame, double Value)[points.Count];
            int idx = 0;
            foreach (var kv in points)
                result[idx++] = (kv.Key, kv.Value);
            return result;
        }

        internal static int ComputeSecondThrowFocusCost(int configuredFirstThrowCost)
        {
            int first = ClampFocusCost(configuredFirstThrowCost);
            return first == DefaultFocusCost
                ? DefaultRazorRang2FocusCost
                : ClampFocusCost(first - 5);
        }

        internal static bool IsJadeStaffWeaponGuid(long guid) => guid == WeaponItemGuid;

        internal static bool IsJadeRazorRangProjectileGuid(long guid) =>
            guid is RazorRangProjectileGuid or RazorRangSecondProjectileGuid;

        internal static long ProjectileForThrow(long actionGuid) => actionGuid switch
        {
            ActionRazorRang1Guid => RazorRangProjectileGuid,
            ActionRazorRang2Guid => RazorRangSecondProjectileGuid,
            _ => throw new ArgumentOutOfRangeException(nameof(actionGuid))
        };

        internal static bool IsJadeRazorRangActionGuid(long guid) =>
            guid == ActionRazorRang1Guid || guid == ActionRazorRang2Guid;

        internal static bool IsJadeCustomActionGuid(long guid) =>
            TryGetClipIdForActionGuid(guid, out _);

        internal static bool IsJadeRuneItemGuid(long guid) =>
            guid == RazorRangRuneItemGuid || guid == RuneSpinningBoItemGuid || guid == RuneStaffSlamItemGuid;

        internal static bool IsManagedItemGuid(long guid) =>
            guid == WeaponItemGuid || IsJadeRuneItemGuid(guid);

        internal static string NormalizeSkinKey(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return DefaultSkinKey;
            return string.Equals(raw.Trim(), EmissiveSkinKey, StringComparison.OrdinalIgnoreCase)
                ? EmissiveSkinKey
                : DefaultSkinKey;
        }

        internal static int ClampFocusCost(int cost) => Math.Clamp(cost, MinFocusCost, MaxFocusCost);

        internal static float ClampAttackSpeedMultiplier(float raw) =>
            float.IsNaN(raw) || float.IsInfinity(raw) ? 1.0f : Math.Clamp(raw, 0.75f, 1.50f);

        internal static float ClampAudioVolume(float raw) =>
            float.IsNaN(raw) || float.IsInfinity(raw) ? DefaultAudioVolume : Math.Clamp(raw, 0.0f, 1.0f);

        internal static bool IsValidGoldenWeaponEnchantment(int enchantmentType, int enchantableItemTypeMask, bool hasModifierRef) =>
            enchantmentType == EnchantmentTypeGolden &&
            (enchantableItemTypeMask & EnchantableItemTypeWeapon) != 0 &&
            hasModifierRef;

        internal static long FrameToRawFP(int frame) =>
            (long)Math.Round((Math.Max(0, frame) / (double)TargetFramerate) * RawFpOne);

        internal static long SecondsToRawFP(double seconds) =>
            (long)Math.Round(Math.Max(0.0, seconds) * RawFpOne);

        internal static long ValueToRawFP(double value) =>
            (long)Math.Round(value * RawFpOne);

        // ---- Motion Clip Timing Resolution ----------------------------------------------------

        internal static JadeActionTimingSpec ResolveTimingFromClip(JadeMotionClip? clip, JadeActionTimingSpec fallback)
        {
            if (clip?.StudioTiming is { } studio && studio.ActionGuid == fallback.ActionGuid)
                return studio;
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
                            if (string.Equals(ev.Tag, "cancel_move", StringComparison.OrdinalIgnoreCase))
                                cancelMove = f;
                            else if (string.Equals(ev.Tag, "cancel_all", StringComparison.OrdinalIgnoreCase) || ev.SubId >= 3)
                                cancelAll = f;
                            else if (string.Equals(ev.Tag, "cancel_action", StringComparison.OrdinalIgnoreCase) || ev.SubId <= 1)
                                cancelAction = f;
                            else
                                cancelAll = f;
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
            int earlyDodge = fallback.EarlyDodgeCancelFrame;
            if (earlyDodge > 0)
            {
                int minDodge = hitWindows.Length > 0 ? hitWindows[0].EndFrame + 1 : startup + 1;
                earlyDodge = Math.Clamp(Math.Max(earlyDodge, minDodge), 1, cancelAction);
                // Guard against landing inside an overridden hit window on custom .jmotion clips.
                for (int i = 0; i < hitWindows.Length; ++i)
                {
                    if (earlyDodge >= hitWindows[i].StartFrame && earlyDodge <= hitWindows[i].EndFrame)
                        earlyDodge = Math.Min(cancelAction, hitWindows[i].EndFrame + 1);
                }
            }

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
                EarlyDodgeCancelFrame = earlyDodge,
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

        // ---- Pure Managed Hold-to-Charge Heavy Attack (B1/B2 windup -> raise -> release) -------

        internal static JadeChargeHoldOutcome StepNormalChargeHold(
            JadeChargeHoldState state,
            int requestId,
            long currentTimeRaw,
            int branchFrame,
            bool isHoldingAttackInput)
        {
            if (state == null) return JadeChargeHoldOutcome.Wait;

            if (state.RequestId != requestId || currentTimeRaw < state.LastTimeRaw)
            {
                state.RequestId = requestId;
                state.HeldTicks = 0;
                state.FirstHeldTimeRaw = -1;
                state.ReleaseSeen = false;
                state.BranchDecided = false;
            }
            state.LastTimeRaw = currentTimeRaw;

            if (state.BranchDecided)
                return JadeChargeHoldOutcome.Wait;

            if (isHoldingAttackInput)
            {
                if (state.FirstHeldTimeRaw < 0)
                    state.FirstHeldTimeRaw = currentTimeRaw;
                ++state.HeldTicks;
            }
            else if (state.HeldTicks > 0 || currentTimeRaw >= FrameToRawFP(2))
            {
                state.ReleaseSeen = true;
            }

            long branchRaw = FrameToRawFP(Math.Max(4, branchFrame));
            if (currentTimeRaw < branchRaw)
                return JadeChargeHoldOutcome.Wait;

            state.BranchDecided = true;
            long heldActionTimeRaw = state.FirstHeldTimeRaw >= 0
                ? Math.Max(0L, currentTimeRaw - state.FirstHeldTimeRaw)
                : 0L;
            if (!isHoldingAttackInput ||
                state.ReleaseSeen ||
                state.HeldTicks < HoldMinTicks ||
                heldActionTimeRaw < SecondsToRawFP(ChargeHoldMinActionSeconds))
                return JadeChargeHoldOutcome.KeepNormalAttack;

            return JadeChargeHoldOutcome.BeginCharge;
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
            return Math.Atan2(forwardZ, forwardX);
        }

        internal static double ComputeOrbitRadiusAtTime(double timeSec, double fullOrbitRadiusMeters)
        {
            double startR = Math.Min(RazorRangSpawnForwardOffsetMeters, fullOrbitRadiusMeters);
            if (RazorRangOrbitRampSeconds <= 1e-4 || timeSec >= RazorRangOrbitRampSeconds)
                return fullOrbitRadiusMeters;
            double u = Math.Clamp(timeSec / RazorRangOrbitRampSeconds, 0.0, 1.0);
            // OutQuad expansion (0.42m -> 1.12m over 0.10s) gives immediate crisp outward whip feel.
            double outQuad = 1.0 - (1.0 - u) * (1.0 - u);
            return startR + (fullOrbitRadiusMeters - startR) * outQuad;
        }

        internal static bool ComputeRazorRangSoftLockAim(
            double originX,
            double originZ,
            double baseAimX,
            double baseAimZ,
            IReadOnlyList<RazorRangSoftLockCandidate>? candidates,
            double maxRangeMeters,
            double minDot,
            double maxCorrectionDeg,
            out double outAimX,
            out double outAimZ,
            out RazorRangSoftLockCandidate chosen,
            double? groundY = null)
        {
            chosen = default;
            double baseLen = Math.Sqrt(baseAimX * baseAimX + baseAimZ * baseAimZ);
            double bx = baseLen > 1e-5 ? baseAimX / baseLen : 0.0;
            double bz = baseLen > 1e-5 ? baseAimZ / baseLen : 1.0;
            outAimX = bx;
            outAimZ = bz;

            if (candidates == null || candidates.Count == 0 || maxRangeMeters <= 0.1)
                return false;

            double bestScore = double.NegativeInfinity;
            double bestDirX = bx;
            double bestDirZ = bz;
            bool found = false;
            bool bestLedge = false;

            for (int i = 0; i < candidates.Count; ++i)
            {
                var c = candidates[i];
                var gate = c.Assess(originX, originZ, bx, bz, maxRangeMeters, minDot, groundY,
                    out double dist, out double dot);
                bool ledge = gate == RazorRangEligibility.Ledge;
                if (gate != RazorRangEligibility.Normal && !ledge) continue;

                // Favor centered targets first, breaking ties toward closer enemies.
                double score = dot * 2.0 - (dist / maxRangeMeters) * 0.35;
                if (!found || (bestLedge && !ledge) || (bestLedge == ledge &&
                    (score > bestScore || (score == bestScore && c.EntityRaw < chosen.EntityRaw))))
                {
                    chosen = c;
                    bestScore = score;
                    bestLedge = ledge;
                    bestDirX = (c.X - originX) / dist;
                    bestDirZ = (c.Z - originZ) / dist;
                    found = true;
                }
            }

            if (!found)
                return false;

            double baseAngle = Math.Atan2(bz, bx);
            double targetAngle = Math.Atan2(bestDirZ, bestDirX);
            double delta = targetAngle - baseAngle;
            while (delta > Math.PI) delta -= 2.0 * Math.PI;
            while (delta < -Math.PI) delta += 2.0 * Math.PI;

            double maxRad = Math.Clamp(maxCorrectionDeg, 0.0, 90.0) * (Math.PI / 180.0);
            double clampedDelta = Math.Clamp(delta, -maxRad, maxRad);
            double finalAngle = baseAngle + clampedDelta;
            outAimX = Math.Cos(finalAngle);
            outAimZ = Math.Sin(finalAngle);
            return true;
        }

        internal static (double X, double Z) OrbitOffset(double time, double duration, double radius, double startAngle)
        {
            double t = Math.Min(time, duration);
            double angle = startAngle + 2 * Math.PI * t / duration;
            double r = ComputeOrbitRadiusAtTime(t, radius);
            return (Math.Cos(angle) * r, Math.Sin(angle) * r);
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
                var offset = OrbitOffset(stateTimeSec + safeDt, safeOrbitDur, orbitRadiusMeters, orbitStartAngleRad);
                double targetX = ownerX + offset.X;
                double targetY = ownerY + chestHeightOffsetMeters;
                double targetZ = ownerZ + offset.Z;

                double vx = (targetX - curX) / safeDt;
                double vy = (targetY - curY) / safeDt;
                double vz = (targetZ - curZ) / safeDt;

                // Clamp orbit speed to prevent violent spikes if hero dashes, rolls, or teleports mid-orbit.
                double speedSq = vx * vx + vy * vy + vz * vz;
                double maxSpeed = RazorRangMaxOrbitSpeedMetersPerSec;
                if (speedSq > maxSpeed * maxSpeed)
                {
                    double scale = maxSpeed / Math.Sqrt(speedSq);
                    vx *= scale;
                    vy *= scale;
                    vz *= scale;
                }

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
