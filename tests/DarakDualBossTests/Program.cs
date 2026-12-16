using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DarakDualBoss;

int passed = 0;
void Check(bool cond, string message)
{
    if (!cond) throw new Exception("FAIL: " + message);
    passed++;
}

// 1. QDB & synthetic GUID uniqueness, DynamicExplicit bit pattern, and non-collision checks
long[] shippedGuids =
{
    DarakDualBossPolicy.NpcDarakMutantHeadGuid,
    DarakDualBossPolicy.DarakMutantHeadEntityDataGuid,
    DarakDualBossPolicy.DarakMutantHeadMovementDataGuid,
    DarakDualBossPolicy.DarakMutantHeadGroundMovementGuid,
    DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid,
    DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid,
    DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid,
    DarakDualBossPolicy.DarakMutantHeadLightHitReactionGuid,
    DarakDualBossPolicy.DarakMutantHeadMediumHitReactionGuid,
    DarakDualBossPolicy.DarakMutantHeadHeavyHitReactionGuid,
    DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid,
    DarakDualBossPolicy.DarakHeadPoisonPuddleGuid,
    DarakDualBossPolicy.PlagueBearLaserPoisonPuddleViewDataGuid,
    DarakDualBossPolicy.SpikedSludgeProjectileDataGuid,
    DarakDualBossPolicy.SpikedSludgeProjectileViewDataGuid,
    DarakDualBossPolicy.TentacleAoeSmallDataGuid,
    DarakDualBossPolicy.TentacleAoeSmallViewDataGuid,
    DarakDualBossPolicy.TentaclePopupEntityDataGuid,
    DarakDualBossPolicy.TentaclePopupViewDataGuid,
    DarakDualBossPolicy.DarakMutantCoordinatorGuid,
    DarakDualBossPolicy.DarakMutantPlagueCoordinatorGuid,
    DarakDualBossPolicy.NpcDarakMutantGuid,
    DarakDualBossPolicy.NpcDarakMutantPlagueSystemGuid,
    DarakDualBossPolicy.DarakMutantEntityDataGuid,
    DarakDualBossPolicy.DarakMutantCharCtrlDataGuid,
    DarakDualBossPolicy.DarakMutantHeadCharCtrlDataGuid,
    DarakDualBossPolicy.TemplateBossControllerGuid,
};
Check(shippedGuids.All(g => g > 0L), "All shipped QDB GUIDs are positive.");
Check(shippedGuids.All(g => !DarakDualBossPolicy.IsDynamicExplicitGuid(g)), "Shipped QDB GUIDs do not have DynamicExplicit top bits.");

long[] privateGuids = DarakDualBossPolicy.AllPrivateDynamicGuids;
Check(privateGuids.Length == 7, "Exactly 7 private DynamicExplicit GUIDs (controller, npc, entityData, poisonPuddle, sludgeOrb, eruptionRing, movementData).");
Check(DarakDualBossPolicy.SyntheticHeadControllerGuid == unchecked((long)0xC000543138330001UL), "SyntheticHeadControllerGuid == 0xC000543138330001.");
Check(DarakDualBossPolicy.PrivateHeadNpcGuid == unchecked((long)0xC000543138330002UL), "PrivateHeadNpcGuid == 0xC000543138330002.");
Check(DarakDualBossPolicy.PrivateHeadEntityDataGuid == unchecked((long)0xC000543138330003UL), "PrivateHeadEntityDataGuid == 0xC000543138330003.");
Check(DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid == unchecked((long)0xC000543138330004UL), "PrivateHeadPoisonPuddleGuid == 0xC000543138330004.");
Check(DarakDualBossPolicy.PrivateHeadSludgeOrbGuid == unchecked((long)0xC000543138330005UL), "PrivateHeadSludgeOrbGuid == 0xC000543138330005.");
Check(DarakDualBossPolicy.PrivateHeadEruptionRingGuid == unchecked((long)0xC000543138330006UL), "PrivateHeadEruptionRingGuid == 0xC000543138330006.");
Check(DarakDualBossPolicy.PrivateHeadMovementDataGuid == unchecked((long)0xC000543138330008UL), "PrivateHeadMovementDataGuid == 0xC000543138330008.");
foreach (long pg in privateGuids)
{
    Check(DarakDualBossPolicy.IsDynamicExplicitGuid(pg), $"Private GUID 0x{pg:X16} has AssetGuidType.DynamicExplicit (top 2 bits == 3).");
    Check(DarakDualBossPolicy.IsPrivateDynamicGuid(pg), $"Private GUID 0x{pg:X16} matches T-183 prefix 0xC00054313833xxxx.");
    Check(((ulong)pg >> 62) == 3UL, $"Private GUID 0x{pg:X16} unsigned shift >> 62 == 3.");
}
Check(!DarakDualBossPolicy.IsDynamicExplicitGuid(4901830000000001831L), "Legacy positive synthetic GUID is rejected as non-DynamicExplicit.");
Check(!DarakDualBossPolicy.IsPrivateDynamicGuid(unchecked((long)0xC000543137350001UL)), "T-175 WingedMother GUID prefix is distinct from T-183.");

long[] allGuids = shippedGuids.Concat(privateGuids).ToArray();
Check(allGuids.Distinct().Count() == allGuids.Length, "All Darak dual-boss shipped and private GUIDs are distinct.");

string strippedPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "ArsenalTests", "stripped_guids_22928553.json"));
if (!File.Exists(strippedPath))
    strippedPath = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "tests", "ArsenalTests", "stripped_guids_22928553.json"));
Check(File.Exists(strippedPath), "stripped_guids_22928553.json exists for collision check.");
var strippedSet = new HashSet<long>(JsonSerializer.Deserialize<long[]>(File.ReadAllText(strippedPath))!);
foreach (long pg in privateGuids)
    Check(!strippedSet.Contains(pg), $"Private GUID 0x{pg:X16} does not collide with stripped 22928553 GUIDs.");

// 1b. Physics collider, DamageReceiver hitbox, snappy locomotion, poison puddle, sludge orb, eruption ring, and enrage invariants
Check(DarakDualBossPolicy.HeadCullingBoundsRaw == 60L * DarakDualBossPolicy.FpOne, "Head culling bounds match 60m arena-wide extents.");
Check(DarakDualBossPolicy.HeadVisionRadiusRaw == 60L * DarakDualBossPolicy.FpOne, "Head VisionRadius is 60m so long-range pursuit never drops aggro.");
Check(DarakDualBossPolicy.HeadAcceptanceDistRaw > DarakDualBossPolicy.HeadMaxPursuitDistanceRaw, "Head AcceptanceDist (100m) > MaxPursuitDistance (60m) so BypassDecorator always skips MoveToTask (zero skating).");
Check(DarakDualBossPolicy.HeadColliderRadiusRaw == 49152L, "Head physics cylinder radius is 0.75m (49152).");
Check(DarakDualBossPolicy.HeadColliderHeightRaw == 104858L, "Head physics cylinder height is 1.60m (104858).");
Check(DarakDualBossPolicy.HeadDamageReceiverRadiusRaw >= DarakDualBossPolicy.HeadColliderRadiusRaw, "Head DamageReceiver radius >= physics collider radius.");
Check(DarakDualBossPolicy.HeadDamageReceiverHeightRaw >= DarakDualBossPolicy.HeadColliderHeightRaw, "Head DamageReceiver height >= physics collider height.");

// 1c. T-194 deferred combat-physics promotion invariants & counterexamples (preserve vanilla spawn flight f=0..296)
Check(DarakDualBossPolicy.DarakMutantHeadCharCtrlDataGuid == 4381682650162677348L,
    "Vanilla darakMutantHeadCharCtrlData GUID verified (CollidersMask = 0x00400800).");
Check(DarakDualBossPolicy.DarakMutantHeadCharCtrlDataGuid != DarakDualBossPolicy.DarakMutantCharCtrlDataGuid,
    "Head spawn CharCtrlData GUID is distinct from combat darakMutantCharCtrlData GUID.");
Check(DarakDualBossPolicy.PhysicsLayerCharacter == 9, "Character physics layer index is 9.");
Check(DarakDualBossPolicy.PhysicsColliderTypeCylinder == 3, "PhysicsColliderType.Cylinder enum value is 3.");
Check(DarakDualBossPolicy.PhysicsColliderTypeNone == 6, "PhysicsColliderType.None enum value is 6.");
Check(DarakDualBossPolicy.NeedsCombatPhysicsPromotion(DarakDualBossPolicy.PhysicsColliderTypeNone, DarakDualBossPolicy.DarakMutantHeadCharCtrlDataGuid),
    "Vanilla spawn-flight physics (None + head CharCtrlData) requires promotion on [wake].");
Check(DarakDualBossPolicy.NeedsCombatPhysicsPromotion(DarakDualBossPolicy.PhysicsColliderTypeCylinder, DarakDualBossPolicy.DarakMutantHeadCharCtrlDataGuid),
    "Counterexample: Cylinder collider alone with head CharCtrlData still requires promotion.");
Check(DarakDualBossPolicy.NeedsCombatPhysicsPromotion(DarakDualBossPolicy.PhysicsColliderTypeCylinder, 0L),
    "Counterexample: Cylinder collider with empty CharCtrlData GUID still requires promotion.");
Check(DarakDualBossPolicy.NeedsCombatPhysicsPromotion(DarakDualBossPolicy.PhysicsColliderTypeNone, DarakDualBossPolicy.DarakMutantCharCtrlDataGuid),
    "Counterexample: Combat CharCtrlData alone with None collider still requires promotion.");
Check(DarakDualBossPolicy.NeedsCombatPhysicsPromotion(1, DarakDualBossPolicy.DarakMutantCharCtrlDataGuid),
    "Counterexample: Non-Cylinder collider type with combat CharCtrlData still requires promotion.");
Check(!DarakDualBossPolicy.NeedsCombatPhysicsPromotion(DarakDualBossPolicy.PhysicsColliderTypeCylinder, DarakDualBossPolicy.DarakMutantCharCtrlDataGuid),
    "Promoted combat physics (Cylinder + DarakMutantCharCtrlData) does NOT re-trigger promotion.");
Check(DarakDualBossPolicy.NeedsCombatPhysicsPromotion(DarakDualBossPolicy.PhysicsColliderTypeNone, DarakDualBossPolicy.DarakMutantHeadCharCtrlDataGuid),
    "Rollback counterexample: reverting back to None + head CharCtrlData re-triggers promotion cleanly.");
Check(DarakDualBossPolicy.LeapPoisonTerrainCheckMinYRaw == -131072L &&
      DarakDualBossPolicy.LeapPoisonTerrainCheckMaxYRaw == 65536L &&
      DarakDualBossPolicy.LeapPoisonTerrainCheckMinYRaw < 0L &&
      DarakDualBossPolicy.LeapPoisonTerrainCheckMaxYRaw > 0L,
    "Poison puddle TerrainCheckHeight follows Quantum convention X=-2.0 < 0 < Y=+1.0.");
Check(DarakDualBossPolicy.PlagueBearLaserPoisonPuddleViewDataGuid == 1585211975892662442L, "PlagueBearLaserPoisonPuddleViewDataGuid verified.");
Check(DarakDualBossPolicy.SpikedSludgeProjectileViewDataGuid == 2932509416740954746L, "SpikedSludgeProjectileViewDataGuid verified (20/20 textured).");
Check(DarakDualBossPolicy.TentacleAoeSmallViewDataGuid == 4236665518916754509L, "TentacleAoeSmallViewDataGuid verified (14/14 textured).");
Check(DarakDualBossPolicy.TentaclePopupEntityDataGuid == 1999764700697118155L, "TentaclePopupEntityDataGuid verified.");
Check(DarakDualBossPolicy.TentaclePopupViewDataGuid == 2065042340752511473L, "TentaclePopupViewDataGuid verified.");
Check(DarakDualBossPolicy.HeadPoisonPuddleDamageRadiusRaw == 114688L, "Cloned poison puddle DamageRadius is 1.75m (114688).");
Check(DarakDualBossPolicy.DamageSchoolPlague == 7, "DamageSchool.Plague verified enum value is 7.");
Check(DarakDualBossPolicy.HeadMainCombatSpeedRaw == 0L, "Head MainCombatSpeed is 0 (zero deadLoop ice-skating).");
Check(DarakDualBossPolicy.HeadMaxPlanarSpeedRaw == 0L, "Cloned MovementData keeps MaxPlanarSpeed = 0.");
Check(DarakDualBossPolicy.HeadRotationChangeSpeedRaw == 24903680L, "Cloned MovementData raises RotationChangeSpeed to 380 deg/s (24903680).");
Check(DarakDualBossPolicy.HeadAcceptanceDistRaw >= 100L * DarakDualBossPolicy.FpOne, "Head AcceptanceDist >= 100m so BypassDecorator skips MoveToTask into OrientToTask.");
Check(DarakDualBossPolicy.HeadOrientBypassAngleRaw == 10L * DarakDualBossPolicy.FpOne, "Head OrientBypassAngle is 10 deg.");
Check(DarakDualBossPolicy.HeadOrientAcceptanceAngleRaw == 5L * DarakDualBossPolicy.FpOne, "Head OrientAcceptanceAngle is 5 deg.");
Check(DarakDualBossPolicy.HeadTargetPredictionLookaheadRaw == 19661L, "Head TargetPredictionLookaheadTime is 0.30s (19661).");
Check(DarakDualBossPolicy.HeadCooldownVariationFracRaw == 7864L, "Head cooldown VariationFrac is 0.12 (7864).");
Check(DarakDualBossPolicy.CmpInRange == 7, "CmpInRange PackedBits == 7 (0b111: min + max + inside-range AND, matching QDB).");
Check(DarakDualBossPolicy.CmpGreaterOrEqual == 1 && DarakDualBossPolicy.CmpLessOrEqual == 2 && DarakDualBossPolicy.CmpAngle == 0, "PackedBits comparison constants match QDB.");
Check(DarakDualBossPolicy.CooldownFlagRangedRetaliation == 4, "CooldownFlagRangedRetaliation == 4.");
Check(DarakDualBossPolicy.HeadRangedRetaliationMinHits == 3 && DarakDualBossPolicy.HeadRangedRetaliationMaxDistRaw == 45L * DarakDualBossPolicy.FpOne, "RangedRetaliation triggers after 3 hits up to 45m.");
Check(DarakDualBossPolicy.HeadSludgeOrbSpeedRaw == (long)(13.5 * DarakDualBossPolicy.FpOne), "Sludge orb speed is 13.5 m/s.");
Check(DarakDualBossPolicy.HeadSludgeOrbGravityRaw == 2L * DarakDualBossPolicy.FpOne, "Sludge orb gravity is 2.0 m/s^2.");
Check(DarakDualBossPolicy.HeadSludgeOrbLifetimeRaw == 170394L, "Sludge orb lifetime is 2.6s.");
Check(DarakDualBossPolicy.HeadEruptionAnticipationRaw == 9830L, "Eruption ring anticipation is 0.15s.");
Check(DarakDualBossPolicy.HeadEruptionActiveRaw == 22938L, "Eruption ring active duration is 0.35s.");
Check(DarakDualBossPolicy.HeadEruptionDamageRadiusRaw == 209715L, "Eruption ring radius is 3.2m.");
Check(DarakDualBossPolicy.DoubleSwipeSpeedScaleRaw == 74711L, "Double-Swipe Combo SpeedScale is 1.14x (74711).");
Check(DarakDualBossPolicy.PincerLeapSpeedScalarRaw == 73400L, "Blind-spot pincer leap SpeedScalar is 1.12x (73400).");
Check(DarakDualBossPolicy.EnragedHeadSpeedScalarRaw == 83886L, "Enraged ActionRuntime.SpeedScalar is 1.28x (83886).");
Check(DarakDualBossPolicy.EnragedMutantSpeedScalarRaw == 72090L, "Enraged mutant SpeedScalar is 1.10x (72090).");
Check(DarakDualBossPolicy.ResolveHeadActionSpeedScalarRaw(false, false) == DarakDualBossPolicy.FpOne, "Normal head SpeedScalar stays 1.0x.");
Check(DarakDualBossPolicy.ResolveHeadActionSpeedScalarRaw(false, true) == 73400L, "Pincer ambush head SpeedScalar resolves to 1.12x (73400).");
Check(DarakDualBossPolicy.ResolveHeadActionSpeedScalarRaw(true, false) == 83886L, "Enraged head SpeedScalar resolves to 1.28x (83886).");
Check(DarakDualBossPolicy.ResolveHeadActionSpeedScalarRaw(true, true) == 83886L, "Enraged head SpeedScalar takes precedence over pincer scalar.");
Check(DarakDualBossPolicy.ResolveMutantActionSpeedScalarRaw(false) == DarakDualBossPolicy.FpOne, "Non-enraged mutant SpeedScalar stays 1.0x.");
Check(DarakDualBossPolicy.ResolveMutantActionSpeedScalarRaw(true) == 72090L, "Enraged mutant SpeedScalar resolves to 1.10x (72090).");

// 2. 9-pattern arena-wide zero-dead-zone tactical moveset & classic 2-move fallback
Check(DarakDualBossPolicy.HeadMoves.Length == 9, "Expanded tactical moveset has 9 distinct ActionSelection specs (including long-range pursuit leap).");
Check(DarakDualBossPolicy.ClassicHeadMoves.Length == 2, "Classic fallback moveset has 2 specs.");
Check(DarakDualBossPolicy.ClassicHeadMoves[0].MaxDistanceRaw == 60L * DarakDualBossPolicy.FpOne, "Classic Leap Attack also supports 60m arena-wide pursuit.");
Check(ReferenceEquals(DarakDualBossPolicy.GetActiveHeadMoves(true), DarakDualBossPolicy.HeadMoves), "GetActiveHeadMoves(true) selects 9-pattern kit.");
Check(ReferenceEquals(DarakDualBossPolicy.GetActiveHeadMoves(false), DarakDualBossPolicy.ClassicHeadMoves), "GetActiveHeadMoves(false) selects 2-move classic kit.");

// Verify every single move in the 9-pattern kit uses ONLY the 2 shipped ActionData GUIDs (zero broken animations)
foreach (var move in DarakDualBossPolicy.HeadMoves)
{
    Check(move.ActionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid ||
          move.ActionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid,
        $"{move.DebugName} uses shipped Leap/Swipe ActionData GUID.");
    Check(move.MaxDistanceRaw > move.MinDistanceRaw, $"{move.DebugName} maxDistance > minDistance.");
    Check(move.MaxAngleDegRaw > 0 && move.MaxAngleDegRaw <= 180 * DarakDualBossPolicy.FpOne, $"{move.DebugName} angle valid.");
    Check(move.CooldownRaw > 0 && move.WeightRaw > 0, $"{move.DebugName} cooldown & weight positive.");
    if (move.HasCombo)
    {
        Check(move.ComboActionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid, $"{move.DebugName} combo follow-up uses shipped HandSwipe GUID.");
        Check(move.ComboProbabilityRaw > 0 && move.ComboProbabilityRaw <= DarakDualBossPolicy.FpOne, $"{move.DebugName} combo probability valid.");
        Check(move.ComboMaxDistanceRaw > 0, $"{move.DebugName} combo maxDistance positive.");
    }
}

// Verify ZERO unconditional distance dead zone across the full 0.5m..60.0m arena span (including 25m..50m long-range chase!)
for (double d = 0.5; d <= 60.0; d += 0.5)
{
    long dRaw = (long)Math.Round(d * DarakDualBossPolicy.FpOne);
    bool covered = DarakDualBossPolicy.HeadMoves.Any(m => !m.HasExtraCondition && dRaw >= m.MinDistanceRaw && dRaw <= m.MaxDistanceRaw);
    Check(covered, $"Zero unconditional distance dead zone at {d:F1}m.");
}

// Verify long-range pursuit (25m..55m) always has >= 2 distinct unconditional leap gap-closers ready
foreach (double farDist in new[] { 15.0, 25.0, 35.0, 45.0, 55.0 })
{
    long farRaw = (long)Math.Round(farDist * DarakDualBossPolicy.FpOne);
    int leapCount = DarakDualBossPolicy.HeadMoves.Count(m =>
        !m.HasExtraCondition &&
        m.ActionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
        farRaw >= m.MinDistanceRaw &&
        farRaw <= m.MaxDistanceRaw);
    Check(leapCount >= 2, $"Long-range {farDist:F0}m has {leapCount} (>= 2) unconditional leap pursuit options.");
}

// Combat action delay gate clearing policy (wake, enraged, and long-range pursuit >= 12m)
Check(DarakDualBossPolicy.ShouldClearCombatActionDelayGate(headWoken: false, headEnraged: false, targetDistanceMeters: 3.0), "Clears delay gate on initial wake.");
Check(DarakDualBossPolicy.ShouldClearCombatActionDelayGate(headWoken: true, headEnraged: true, targetDistanceMeters: 3.0), "Clears delay gate when head is enraged.");
Check(DarakDualBossPolicy.ShouldClearCombatActionDelayGate(headWoken: true, headEnraged: false, targetDistanceMeters: 12.0), "Clears delay gate when chasing at >= 12m.");
Check(DarakDualBossPolicy.ShouldClearCombatActionDelayGate(headWoken: true, headEnraged: false, targetDistanceMeters: 40.0), "Clears delay gate when chasing at 40m.");
Check(!DarakDualBossPolicy.ShouldClearCombatActionDelayGate(headWoken: true, headEnraged: false, targetDistanceMeters: 6.0), "Preserves normal cadence when woken, non-enraged, and close (< 12m).");

// Move 0: Double-Swipe Combo
var m0 = DarakDualBossPolicy.HeadMoves[0];
Check(m0.ActionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid &&
      m0.MinDistanceRaw == 0L && m0.MaxDistanceRaw == (long)(4.4 * DarakDualBossPolicy.FpOne) &&
      m0.MaxAngleDegRaw == 65L * DarakDualBossPolicy.FpOne && m0.CooldownRaw == (long)(0.95 * DarakDualBossPolicy.FpOne) &&
      m0.WeightRaw == 9L * DarakDualBossPolicy.FpOne && m0.SpeedScaleRaw == DarakDualBossPolicy.DoubleSwipeSpeedScaleRaw &&
      m0.HasCombo && m0.ComboProbabilityRaw == (long)(0.70 * DarakDualBossPolicy.FpOne) &&
      m0.ComboTimeoutRaw == (long)(0.25 * DarakDualBossPolicy.FpOne) && m0.ComboMaxDistanceRaw == (long)(4.6 * DarakDualBossPolicy.FpOne),
    "Move 0 matches Double-Swipe Combo spec.");

// Move 1: Reactive Counter-Swipe (TimeSinceHitTakenFromEnemy = 520 <= 1.2s)
var m1 = DarakDualBossPolicy.HeadMoves[1];
Check(m1.ActionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid &&
      m1.MinDistanceRaw == 0L && m1.MaxDistanceRaw == (long)(4.6 * DarakDualBossPolicy.FpOne) &&
      m1.MaxAngleDegRaw == 90L * DarakDualBossPolicy.FpOne && m1.CooldownRaw == (long)(1.4 * DarakDualBossPolicy.FpOne) &&
      m1.WeightRaw == 16L * DarakDualBossPolicy.FpOne && m1.HasCombo &&
      m1.ExtraConditionType == DarakDualBossPolicy.CondTimeSinceHitTakenFromEnemy &&
      m1.ExtraConditionPackedBits == DarakDualBossPolicy.CmpLessOrEqual &&
      m1.ExtraConditionFp1Raw == DarakDualBossPolicy.CounterSwipeHitWindowRaw,
    "Move 1 matches Reactive Counter-Swipe spec (TimeSinceHitTakenFromEnemy = 520 <= 1.2s).");

// Move 2: Plague Leap + Follow-Up Swipe + Eruption Slam (3..60m, RangedRetaliation)
var m2 = DarakDualBossPolicy.HeadMoves[2];
Check(m2.ActionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
      m2.MinDistanceRaw == 3L * DarakDualBossPolicy.FpOne && m2.MaxDistanceRaw == 60L * DarakDualBossPolicy.FpOne &&
      m2.MaxAngleDegRaw == 45L * DarakDualBossPolicy.FpOne && m2.CooldownRaw == (long)(1.35 * DarakDualBossPolicy.FpOne) &&
      m2.WeightRaw == 9L * DarakDualBossPolicy.FpOne && m2.HasCombo &&
      m2.CooldownFlagsInt == DarakDualBossPolicy.CooldownFlagRangedRetaliation,
    "Move 2 matches Plague Leap Slam (3..60m) + RangedRetaliation spec.");

// Move 3: Plague Spit Volley (4.4..36m, RangedRetaliation)
var m3 = DarakDualBossPolicy.HeadMoves[3];
Check(m3.ActionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid &&
      m3.MinDistanceRaw == (long)(4.4 * DarakDualBossPolicy.FpOne) && m3.MaxDistanceRaw == 36L * DarakDualBossPolicy.FpOne &&
      m3.MaxAngleDegRaw == 45L * DarakDualBossPolicy.FpOne && m3.CooldownRaw == (long)(2.5 * DarakDualBossPolicy.FpOne) &&
      m3.WeightRaw == 8L * DarakDualBossPolicy.FpOne && !m3.HasCombo &&
      m3.CooldownFlagsInt == DarakDualBossPolicy.CooldownFlagRangedRetaliation,
    "Move 3 matches Plague Spit Volley (4.4..36m) + RangedRetaliation spec.");

// Move 4: Heal-Punish Reactive Leap (3.5..32m)
var m4 = DarakDualBossPolicy.HeadMoves[4];
Check(m4.ActionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
      m4.MinDistanceRaw == (long)(3.5 * DarakDualBossPolicy.FpOne) && m4.MaxDistanceRaw == 32L * DarakDualBossPolicy.FpOne &&
      m4.MaxAngleDegRaw == 55L * DarakDualBossPolicy.FpOne && m4.CooldownRaw == (long)(1.8 * DarakDualBossPolicy.FpOne) &&
      m4.WeightRaw == 18L * DarakDualBossPolicy.FpOne && m4.ExtraConditionType == DarakDualBossPolicy.CondTargetPlayerIsHealing,
    "Move 4 matches Heal-Punish Reactive Leap spec (TargetPlayerIsHealing = 710).");

// Move 5: Anti-Kite Reactive Spit (10..48m)
var m5 = DarakDualBossPolicy.HeadMoves[5];
Check(m5.ActionGuid == DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid &&
      m5.MinDistanceRaw == 10L * DarakDualBossPolicy.FpOne && m5.MaxDistanceRaw == 48L * DarakDualBossPolicy.FpOne &&
      m5.MaxAngleDegRaw == 55L * DarakDualBossPolicy.FpOne && m5.CooldownRaw == (long)(1.8 * DarakDualBossPolicy.FpOne) &&
      m5.WeightRaw == 16L * DarakDualBossPolicy.FpOne && m5.ExtraConditionType == DarakDualBossPolicy.CondTimeKited &&
      m5.ExtraConditionPackedBits == DarakDualBossPolicy.CmpGreaterOrEqual && m5.ExtraConditionFp0Raw == DarakDualBossPolicy.TimeKitedThresholdRaw,
    "Move 5 matches Anti-Kite Reactive Spit spec (TimeKited = 505 >= 2.5s).");

// Move 6: Low-HP Execution Leap (3..36m)
var m6 = DarakDualBossPolicy.HeadMoves[6];
Check(m6.ActionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
      m6.ExtraConditionType == DarakDualBossPolicy.CondTargetHealthFrac &&
      m6.ExtraConditionPackedBits == DarakDualBossPolicy.CmpLessOrEqual &&
      m6.ExtraConditionFp1Raw == DarakDualBossPolicy.ExecutionTargetHealthFracRaw && m6.HasCombo,
    "Move 6 matches Low-HP Execution Leap spec (TargetHealthFrac = 410 <= 0.40).");

// Move 7: Anti-Idle Pressure Leap (2.8..60m, 90 deg, >= 0.75s)
var m7 = DarakDualBossPolicy.HeadMoves[7];
Check(m7.ActionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
      m7.MaxDistanceRaw == 60L * DarakDualBossPolicy.FpOne && m7.MaxAngleDegRaw == 90L * DarakDualBossPolicy.FpOne &&
      m7.ExtraConditionType == DarakDualBossPolicy.CondTimeSinceLastActionEnded &&
      m7.ExtraConditionPackedBits == DarakDualBossPolicy.CmpGreaterOrEqual &&
      m7.ExtraConditionFp0Raw == DarakDualBossPolicy.AntiIdleThresholdRaw && m7.HasCombo,
    "Move 7 matches Anti-Idle Pressure Leap spec (2.8..60m, 90 deg, TimeSinceLastActionEnded >= 0.75s).");

// Move 8: Relentless Long-Range Pursuit Leap (12..60m, 75 deg, CD 0.85s, Weight 20, RangedRetaliation)
var m8 = DarakDualBossPolicy.HeadMoves[8];
Check(m8.ActionGuid == DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid &&
      m8.MinDistanceRaw == 12L * DarakDualBossPolicy.FpOne && m8.MaxDistanceRaw == 60L * DarakDualBossPolicy.FpOne &&
      m8.MaxAngleDegRaw == 75L * DarakDualBossPolicy.FpOne && m8.CooldownRaw == (long)(0.85 * DarakDualBossPolicy.FpOne) &&
      m8.WeightRaw == 20L * DarakDualBossPolicy.FpOne && !m8.HasExtraCondition && m8.HasCombo &&
      m8.CooldownFlagsInt == DarakDualBossPolicy.CooldownFlagRangedRetaliation,
    "Move 8 matches Relentless Long-Range Pursuit Leap spec (12..60m, CD 0.85s, Weight 20).");

Check(DarakDualBossPolicy.LeapPoisonSpawnFrame >= 60 && DarakDualBossPolicy.LeapPoisonSpawnFrame <= 68,
    "Poison puddle spawn frame aligns with leap landing active window (1.008s..1.117s @ 60fps).");
Check(DarakDualBossPolicy.LeapPoisonSpawnFrame > 0 &&
      DarakDualBossPolicy.LeapPoisonSpawnFrame < DarakDualBossPolicy.LeapPoisonUnspawnFrame &&
      DarakDualBossPolicy.LeapPoisonUnspawnFrame <= DarakDualBossPolicy.LeapClipMaxFrame,
    "Poison puddle spawn/unspawn window fits strictly within 2.48s leap clip.");

// 2b. Spit fan angles (3-orb normal vs 5-orb enraged), ranged spit latching, leap eruption, predictive lead, and pincer geometry
var normalFan = DarakDualBossPolicy.GetSpitFanAnglesDeg(enraged: false);
var enragedFan = DarakDualBossPolicy.GetSpitFanAnglesDeg(enraged: true);
Check(normalFan.SequenceEqual(new[] { -16.0, 0.0, 16.0 }), "Normal spit fan is 3 orbs (-16, 0, +16 deg).");
Check(enragedFan.SequenceEqual(new[] { -28.0, -14.0, 0.0, 14.0, 28.0 }), "Enraged spit fan upgrades to 5 orbs (-28, -14, 0, +14, +28 deg).");
Check(!DarakDualBossPolicy.ShouldLatchRangedSpitAtCastStart(4.0), "Close swipe (< 4.4m) does not latch ranged spit.");
Check(DarakDualBossPolicy.ShouldLatchRangedSpitAtCastStart(4.4), "Swipe at >= 4.4m latches ranged spit.");
Check(DarakDualBossPolicy.ShouldFireRangedSpitVolley(rangedCastLatched: true, targetDistanceMeters: 2.0), "Latched ranged cast still fires spit if player rolled closer.");
Check(DarakDualBossPolicy.ShouldFireRangedSpitVolley(rangedCastLatched: false, targetDistanceMeters: 4.0), "Unlatched swipe fires roll-catch spit when target is >= 4.0m at release.");
Check(!DarakDualBossPolicy.ShouldFireRangedSpitVolley(rangedCastLatched: false, targetDistanceMeters: 3.0), "Melee swipe (< 4.0m, unlatched) does not fire spit.");

Check(!DarakDualBossPolicy.ShouldTriggerLeapEruption(leapLandingNumber: 1, enraged: false), "Normal 1st leap does not spawn eruption ring.");
Check(DarakDualBossPolicy.ShouldTriggerLeapEruption(leapLandingNumber: 2, enraged: false), "Normal 2nd leap spawns eruption ring.");
Check(!DarakDualBossPolicy.ShouldTriggerLeapEruption(leapLandingNumber: 3, enraged: false), "Normal 3rd leap does not spawn eruption ring.");
Check(DarakDualBossPolicy.ShouldTriggerLeapEruption(leapLandingNumber: 4, enraged: false), "Normal 4th leap spawns eruption ring.");
Check(DarakDualBossPolicy.ShouldTriggerLeapEruption(leapLandingNumber: 1, enraged: true), "Enraged leap spawns eruption ring on EVERY leap (1st).");
Check(DarakDualBossPolicy.ShouldTriggerLeapEruption(leapLandingNumber: 3, enraged: true), "Enraged leap spawns eruption ring on EVERY leap (3rd).");

// Tentacle ground-spike ambush gating (always on enraged; on normal eruption leap only if far + CD ready)
Check(DarakDualBossPolicy.ShouldSpawnTentacleAmbushOnLeap(enraged: true, leapLandingNumber: 1, targetDistanceMeters: 2.0, framesSinceLastAmbush: 10),
    "Enraged leap always spawns tentacle ambush.");
Check(DarakDualBossPolicy.ShouldSpawnTentacleAmbushOnLeap(enraged: false, leapLandingNumber: 2, targetDistanceMeters: 8.5, framesSinceLastAmbush: 500),
    "Normal eruption leap at >= 7.5m with cooldown elapsed spawns long-range tentacle ambush.");
Check(!DarakDualBossPolicy.ShouldSpawnTentacleAmbushOnLeap(enraged: false, leapLandingNumber: 2, targetDistanceMeters: 5.0, framesSinceLastAmbush: 500),
    "Normal eruption leap at close range (< 7.5m) does not spawn tentacle ambush.");
Check(!DarakDualBossPolicy.ShouldSpawnTentacleAmbushOnLeap(enraged: false, leapLandingNumber: 2, targetDistanceMeters: 9.0, framesSinceLastAmbush: 200),
    "Normal long-range tentacle ambush respects 450-frame cooldown.");
Check(!DarakDualBossPolicy.ShouldSpawnTentacleAmbushOnLeap(enraged: false, leapLandingNumber: 1, targetDistanceMeters: 10.0, framesSinceLastAmbush: 500),
    "Non-eruption normal leap does not spawn tentacle ambush.");

// Blind-spot pincer geometry
Check(DarakDualBossPolicy.IsTargetBlindSpotPincer(0.0, 1.0, 0.0, 0.0, 0.0, -5.0), "Player facing away (180 deg) from head is blind-spot pincer.");
Check(DarakDualBossPolicy.IsTargetBlindSpotPincer(0.0, 1.0, 0.0, 0.0, 5.0, 0.0), "Player facing perpendicular (90 deg) to head is blind-spot pincer.");
Check(!DarakDualBossPolicy.IsTargetBlindSpotPincer(0.0, 1.0, 0.0, 0.0, 0.0, 5.0), "Player facing directly toward head (0 deg) is NOT blind-spot pincer.");
Check(!DarakDualBossPolicy.IsTargetBlindSpotPincer(0.0, 1.0, 0.0, 0.0, 0.0, -1.0), "Too-close target (< 1.5m) is not treated as pincer leap.");

// Predictive lead aiming math
DarakDualBossPolicy.ComputePredictiveLeadPoint(10.0, 20.0, 0.0, 0.0, 0.25, 2.4, out double aimX0, out double aimZ0);
Check(Math.Abs(aimX0 - 10.0) < 1e-6 && Math.Abs(aimZ0 - 20.0) < 1e-6, "Stationary target produces zero lead offset.");
DarakDualBossPolicy.ComputePredictiveLeadPoint(10.0, 20.0, 4.0, 0.0, 0.25, 2.4, out double aimX1, out double aimZ1);
Check(Math.Abs(aimX1 - 11.0) < 1e-6 && Math.Abs(aimZ1 - 20.0) < 1e-6, "Strafing target (4 m/s * 0.25s) leads +1.0m along velocity.");
DarakDualBossPolicy.ComputePredictiveLeadPoint(10.0, 20.0, 50.0, 0.0, 0.35, 2.4, out double aimX2, out double aimZ2);
Check(Math.Abs(aimX2 - 12.4) < 1e-6 && Math.Abs(aimZ2 - 20.0) < 1e-6, "High-speed target lead offset clamps cleanly to maxLeadOffsetMeters (2.4m).");
Check(Math.Abs(DarakDualBossPolicy.ComputeSpitLeadTimeSec(13.5) - 0.35) < 1e-6, "Spit lead time clamps at MaxSpitLeadTimeSec (0.35s).");
Check(Math.Abs(DarakDualBossPolicy.ComputeSpitLeadTimeSec(2.7) - 0.20) < 1e-6, "Spit lead time scales linearly with distance / 13.5 m/s.");

// 2c. SpawnFrame grace-window removal policy (Part 1 regression guard)
Check(DarakDualBossPolicy.EncounterRemovalGraceFrames == 30, "Encounter removal grace window is 30 frames.");
Check(!DarakDualBossPolicy.ShouldRemoveEncounter(isVerified: false, frameNumber: 500, spawnFrame: 100, mutantAlive: false, headAlive: false),
    "Predicted/view frame NEVER removes encounter even after grace window.");
Check(!DarakDualBossPolicy.ShouldRemoveEncounter(isVerified: true, frameNumber: 129, spawnFrame: 100, mutantAlive: false, headAlive: false),
    "Verified frame inside SpawnFrame + 30 grace window does NOT remove encounter.");
Check(DarakDualBossPolicy.ShouldRemoveEncounter(isVerified: true, frameNumber: 130, spawnFrame: 100, mutantAlive: false, headAlive: false),
    "Verified frame at SpawnFrame + 30 with both dead removes encounter.");
Check(!DarakDualBossPolicy.ShouldRemoveEncounter(isVerified: true, frameNumber: 200, spawnFrame: 100, mutantAlive: true, headAlive: false),
    "Encounter stays alive while mutant is alive.");
Check(!DarakDualBossPolicy.ShouldRemoveEncounter(isVerified: true, frameNumber: 200, spawnFrame: 100, mutantAlive: false, headAlive: true),
    "Encounter stays alive while head is alive.");
Check(!DarakDualBossPolicy.ShouldRemoveEncounterBeforePhase2(isVerified: false), "Predicted frame cannot remove stale encounter on phase < 2.");
Check(DarakDualBossPolicy.ShouldRemoveEncounterBeforePhase2(isVerified: true), "Verified frame can remove stale encounter on phase < 2.");

// 2c-ii. Head dies last -> hold encounter until both death cues (0ms + 650ms) finish, with hard frame ceiling
Check(DarakDualBossPolicy.DeathAudioHoldTimeSec == 0.75f, "Death audio hold threshold is 0.75s (> 0.65s head-drop cue).");
Check(DarakDualBossPolicy.DeathAudioMaxHoldFrames == 90, "Death audio hold has a 90-frame hard ceiling.");
Check(!DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists: false, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 0.10f, 500, 495),
    "Never holds encounter when head entity no longer exists.");
Check(DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists: true, actionGuid: DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid, 0.40f, frameNumber: 502, bothDeadFrame: 500),
    "Holds briefly (entry grace < 6 frames) right as head dies before DeathReaction starts.");
Check(!DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists: true, actionGuid: DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid, 0.40f, frameNumber: 506, bothDeadFrame: 500),
    "Stops holding after entry grace if head never entered DeathReaction.");
Check(DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists: true, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 0.00f, frameNumber: 501, bothDeadFrame: 500),
    "Holds encounter at DeathReaction t=0.00s so EvtDeathScreech plays.");
Check(DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists: true, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 0.65f, frameNumber: 540, bothDeadFrame: 500),
    "Holds encounter through DeathReaction t=0.65s so EvtDeathHeadDrop plays.");
Check(!DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists: true, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 0.75f, frameNumber: 546, bothDeadFrame: 500),
    "Releases encounter once DeathReaction reaches 0.75s.");
Check(!DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(headExists: true, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 0.20f, frameNumber: 590, bothDeadFrame: 500),
    "Hard 90-frame ceiling prevents stalled cleanup even if actionTimeSec stops advancing.");

// End-to-end simulation: Head dies last (Mutant already dead) -> both death cues fire before encounter removal
{
    var deathSched = new DarakHeadAudioScheduler();
    Span<uint> deathBuf = stackalloc uint[8];
    var fired = new List<uint>();
    int spawnFrame = 100;
    int bothDeadFrame = 500;
    bool removed = false;
    float[] simTimes = { 0.00f, 0.20f, 0.65f, 0.76f };
    int[] simFrames = { 500, 512, 539, 546 };
    for (int i = 0; i < simTimes.Length; ++i)
    {
        if (removed) break;
        int c = deathSched.EvaluateDueCues(777UL, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 42, simTimes[i], false, false, deathBuf);
        for (int j = 0; j < c; ++j) fired.Add(deathBuf[j]);
        bool hold = DarakDualBossPolicy.ShouldHoldEncounterForDeathAudio(true, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, simTimes[i], simFrames[i], bothDeadFrame);
        if (!hold && DarakDualBossPolicy.ShouldRemoveEncounter(true, simFrames[i], spawnFrame, mutantAlive: false, headAlive: false))
            removed = true;
    }
    Check(fired.SequenceEqual(new[] { DarakHeadAudioCatalog.EvtDeathScreech, DarakHeadAudioCatalog.EvtDeathHeadDrop }),
        "Head dies last -> both EvtDeathScreech (0ms) and EvtDeathHeadDrop (650ms) fire before encounter removal.");
    Check(deathSched.SawDeathReaction, "Head dies last -> SawDeathReaction latched so StopAll preserves death screech.");
    Check(removed, "Head dies last -> encounter cleanly removed once DeathReaction passes 0.75s.");
}

// 2d. DarakHeadAudioCatalog & DarakHeadAudioScheduler tests (Part 2)
Check(DarakHeadAudioCatalog.CharacterSoundBankId == 436743010u, "All curated events come from global Character SoundBank (436743010).");
Check(DarakHeadAudioCatalog.AllCuratedEventIds.All(id => id != 0u), "All curated Wwise event IDs are non-zero.");
Check(DarakHeadAudioCatalog.AllCuratedEventIds.Distinct().Count() == DarakHeadAudioCatalog.AllCuratedEventIds.Length,
    "All 21 curated Wwise event IDs in AllCuratedEventIds are distinct.");
Check(DarakHeadAudioCatalog.EnrageOneShotEvents.SequenceEqual(new[] { 1903996439u, 2047945809u }), "Enrage one-shots match #38.");
Check(DarakHeadAudioCatalog.EruptionRingOneShotEvents.SequenceEqual(new[] { 2630136485u, 505169536u }), "Eruption ring one-shots match #38.");

var sched = new DarakHeadAudioScheduler();
Span<uint> buf = stackalloc uint[8];

// Spawn cues: 250ms, 1600ms, 3200ms
Check(sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid, 1, 0.10f, false, false, buf) == 0, "Spawn t=0.10s -> 0 cues.");
int n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid, 1, 0.25f, false, false, buf);
Check(n == 1 && buf[0] == 2047945810u, "Spawn t=0.25s fires gore/blood 2047945810u.");
Check(sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid, 1, 0.30f, false, false, buf) == 0, "Spawn cue does not double-fire on same castId.");
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid, 1, 3.25f, false, false, buf);
Check(n == 2 && buf[0] == 4291226109u && buf[1] == 2518805293u, "Spawn t=3.25s fires tentacle drop + wake shriek.");

// Leap normal vs eruption cues
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid, 2, 1.10f, false, false, buf);
Check(n == 4 && buf[0] == 779784167u && buf[1] == 3344079476u && buf[2] == 1468519151u && buf[3] == 2917826531u,
    "Normal leap fires telegraph, whoosh, impact, suction slap (2917826531u).");
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid, 3, 1.10f, false, true, buf);
Check(n == 4 && buf[0] == 779784167u && buf[1] == 3344079476u && buf[2] == 1468519151u && buf[3] == 2630136485u,
    "Eruption/enraged leap swaps 1080ms cue to DarakCombatSludgeBlastExplode (2630136485u).");

// Swipe melee vs ranged spit cues
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid, 4, 0.60f, rangedSpitMode: false, useEruptionLeapAudio: false, buf);
Check(n == 3 && buf[0] == 3539112778u && buf[1] == 2856515848u && buf[2] == 1033008447u,
    "Melee handSwipe fires grunt, sharp whoosh, heavy sweep.");
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid, 5, 0.50f, rangedSpitMode: true, useEruptionLeapAudio: false, buf);
Check(n == 2 && buf[0] == 2641046335u && buf[1] == 3480849533u,
    "Ranged spit handSwipe fires spit antic + sludge pump.");

// Hit reactions (Light / Medium / Heavy)
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadLightHitReactionGuid, 6, 0.0f, false, false, buf);
Check(n == 1 && buf[0] == 4251020015u, "Light hit reaction fires 4251020015u at 0ms.");
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadMediumHitReactionGuid, 7, 0.0f, false, false, buf);
Check(n == 1 && buf[0] == 4251020012u, "Medium hit reaction fires 4251020012u at 0ms.");
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadHeavyHitReactionGuid, 8, 0.0f, false, false, buf);
Check(n == 1 && buf[0] == 1650446479u, "Heavy hit reaction fires 1650446479u at 0ms.");

// Death cues + SawDeathReaction flag
Check(!sched.SawDeathReaction, "SawDeathReaction false before death action.");
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 9, 0.0f, false, false, buf);
Check(n == 1 && buf[0] == 2023201644u && sched.SawDeathReaction, "Death reaction fires screech (2023201644u) at 0ms and latches SawDeathReaction.");
n = sched.EvaluateDueCues(100UL, DarakDualBossPolicy.DarakMutantHeadDeathReactionGuid, 9, 0.65f, false, false, buf);
Check(n == 1 && buf[0] == 1539467028u, "Death reaction fires wet head-drop (1539467028u) at 650ms.");
sched.Reset();
Check(!sched.SawDeathReaction && sched.FiredMask == 0u && sched.LastHeadRaw == 0UL, "Scheduler Reset clears state.");

// 3. Encounter scope classification & toggle filtering
Check(DarakDualBossPolicy.IsDarakCoordinatorGuid(DarakDualBossPolicy.DarakMutantCoordinatorGuid), "Normal coordinator recognized.");
Check(DarakDualBossPolicy.IsDarakCoordinatorGuid(DarakDualBossPolicy.DarakMutantPlagueCoordinatorGuid), "PlagueSystem coordinator recognized.");
Check(!DarakDualBossPolicy.IsDarakCoordinatorGuid(12345L), "Unrelated coordinator rejected.");

Check(DarakDualBossPolicy.ClassifyEncounter(DarakDualBossPolicy.DarakMutantCoordinatorGuid, DarakDualBossPolicy.SewerDarakZoneGuid, false) == DarakEncounterScope.Sewer,
    "Sewer Darak classified as Sewer.");
Check(DarakDualBossPolicy.ClassifyEncounter(DarakDualBossPolicy.DarakMutantPlagueCoordinatorGuid, -123, true) == DarakEncounterScope.Crucible,
    "Crucible Darak classified as Crucible.");
Check(DarakDualBossPolicy.ClassifyEncounter(DarakDualBossPolicy.DarakMutantPlagueCoordinatorGuid, -123, false) == DarakEncounterScope.PlagueOutbreak,
    "World outbreak Darak classified as PlagueOutbreak.");
Check(DarakDualBossPolicy.ClassifyEncounter(999L, DarakDualBossPolicy.SewerDarakZoneGuid, false) == DarakEncounterScope.Unknown,
    "Non-Darak coordinator classified as Unknown.");

Check(DarakDualBossPolicy.IsScopeEnabled(DarakEncounterScope.Sewer, true, false, false), "Sewer toggle enables Sewer.");
Check(!DarakDualBossPolicy.IsScopeEnabled(DarakEncounterScope.Sewer, false, true, true), "Sewer toggle disables Sewer when false.");
Check(DarakDualBossPolicy.IsScopeEnabled(DarakEncounterScope.Crucible, false, true, false), "Crucible toggle enables Crucible.");
Check(DarakDualBossPolicy.IsScopeEnabled(DarakEncounterScope.PlagueOutbreak, false, false, true), "PlagueOutbreak toggle enables PlagueOutbreak.");
Check(!DarakDualBossPolicy.IsScopeEnabled(DarakEncounterScope.Unknown, true, true, true), "Unknown scope never enabled.");

// 4. Config clamping
Check(DarakDualBossPolicy.ClampHpMultiplier(float.NaN) == DarakDualBossPolicy.DefaultHpMultiplier, "NaN HP multiplier falls back to default.");
Check(DarakDualBossPolicy.ClampHpMultiplier(0.01f) == DarakDualBossPolicy.MinStatMultiplier, "HP multiplier clamps lower bound.");
Check(DarakDualBossPolicy.ClampHpMultiplier(99f) == DarakDualBossPolicy.MaxHpMultiplier, "HP multiplier clamps upper bound.");
Check(DarakDualBossPolicy.ClampDamageMultiplier(float.PositiveInfinity) == DarakDualBossPolicy.DefaultDamageMultiplier, "Inf damage multiplier falls back to default.");
Check(DarakDualBossPolicy.ClampDamageMultiplier(0.05f) == DarakDualBossPolicy.MinStatMultiplier, "Damage multiplier clamps lower bound.");
Check(DarakDualBossPolicy.ClampDamageMultiplier(20f) == DarakDualBossPolicy.MaxDamageMultiplier, "Damage multiplier clamps upper bound.");

// 5. MainBossProxy, dual-HUD subordinate gating, World Plague Outbreak HUD trim, zone-0 safety, coordinator slot binding, subordinate kill & enrage state
Check(DarakDualBossPolicy.ShouldMarkHeadAsMainBossProxy(true), "Marks head as isMainBossProxy=true in TrueDualBoss mode.");
Check(!DarakDualBossPolicy.ShouldMarkHeadAsMainBossProxy(false), "Keeps head isMainBossProxy=false in subordinate mode.");
Check(DarakDualBossPolicy.ShouldUseDualBossHud(true, true), "Uses dual boss HUD when TrueDualBoss && EnableDualBossHud.");
Check(!DarakDualBossPolicy.ShouldUseDualBossHud(false, true), "Subordinate mode never suppresses head overhead bar or forces dual boss HUD.");
Check(!DarakDualBossPolicy.ShouldUseDualBossHud(true, false), "Dual boss HUD stays off when EnableDualBossHud=false.");
Check(DarakDualBossPolicy.ComputeAliveBossCount(true, true) == 2, "Alive count == 2 when both alive.");
Check(DarakDualBossPolicy.ComputeAliveBossCount(true, false) == 1, "Alive count == 1 when only mutant alive.");
Check(DarakDualBossPolicy.ComputeAliveBossCount(false, true) == 1, "Alive count == 1 when only head alive.");
Check(DarakDualBossPolicy.ComputeAliveBossCount(false, false) == 0, "Alive count == 0 when both dead.");
Check(DarakDualBossPolicy.ShouldExpandBossHudElements(1, 2, false), "Expands Boss HUD when 2 bosses alive but only 1 group exists.");
Check(DarakDualBossPolicy.ShouldExpandBossHudElements(2, 2, false), "Expands/refreshes Boss HUD when 2 bosses alive and 2nd group is inactive.");
Check(!DarakDualBossPolicy.ShouldExpandBossHudElements(2, 2, true), "Does not re-expand when both groups already active.");
Check(!DarakDualBossPolicy.ShouldExpandBossHudElements(1, 1, false), "Does not expand when only 1 boss is alive.");
Check(DarakDualBossPolicy.ShouldTrimBossHudElements(2, 1, true), "Trims lingering 2nd HUD bar after first kill.");
Check(!DarakDualBossPolicy.ShouldTrimBossHudElements(2, 2, true), "Does not trim when both bosses are alive.");
Check(!DarakDualBossPolicy.ShouldTrimBossHudElements(2, 1, false), "Does not trim when extra group is already inactive.");
Check(!DarakDualBossPolicy.ShouldTrimBossHudElements(2, 0, true), "Does not trim when aliveCount == 0 (let native fade-out run).");
Check(DarakDualBossPolicy.ShouldRestoreSingleBossHudOnReset(hasActiveEncounter: false, isOwnedMultiStrategy: true, resetPending: true), "Restores SingleBossHealthBarStrategy on encounter reset back to Phase 1.");
Check(!DarakDualBossPolicy.ShouldRestoreSingleBossHudOnReset(hasActiveEncounter: true, isOwnedMultiStrategy: true, resetPending: true), "Never restores SingleBoss strategy while Phase-2 encounter is active.");
Check(!DarakDualBossPolicy.ShouldRestoreSingleBossHudOnReset(hasActiveEncounter: false, isOwnedMultiStrategy: false, resetPending: true), "Never replaces foreign strategy on reset.");
Check(!DarakDualBossPolicy.ShouldRestoreSingleBossHudOnReset(hasActiveEncounter: false, isOwnedMultiStrategy: true, resetPending: false), "Does not restore SingleBoss strategy on normal victory fade-out.");
Check(!DarakDualBossPolicy.ShouldIndexEncounterByZone(0), "Zone 0 (World Plague Outbreak) is never indexed into EncountersByZone.");
Check(DarakDualBossPolicy.ShouldIndexEncounterByZone(DarakDualBossPolicy.SewerDarakZoneGuid), "Non-zero Sewer zone is indexed.");

Check(DarakDualBossPolicy.ShouldBindHeadToCoordinator(true, 2, true, true), "Binds head into empty slot 2 in Phase 2 true dual-boss.");
Check(!DarakDualBossPolicy.ShouldBindHeadToCoordinator(false, 2, true, true), "Does not bind head in subordinate mode.");
Check(!DarakDualBossPolicy.ShouldBindHeadToCoordinator(true, 1, true, true), "Does not bind head before Phase 2.");
Check(!DarakDualBossPolicy.ShouldBindHeadToCoordinator(true, 2, false, true), "Does not bind dead head.");
Check(!DarakDualBossPolicy.ShouldBindHeadToCoordinator(true, 2, true, false), "Does not overwrite non-empty slot 2.");

Check(DarakDualBossPolicy.ShouldKillSubordinateHead(false, 2, false, true), "Subordinate head killed when mutant dies in Phase 2.");
Check(!DarakDualBossPolicy.ShouldKillSubordinateHead(true, 2, false, true), "True dual-boss keeps head alive when mutant dies.");
Check(!DarakDualBossPolicy.ShouldKillSubordinateHead(false, 2, true, true), "Subordinate head stays alive while mutant lives.");

DarakDualBossPolicy.ComputeEnrageState(true, true, true, false, out bool mEnr1, out bool hEnr1);
Check(mEnr1 && !hEnr1, "Mutant enraged when head falls first.");
DarakDualBossPolicy.ComputeEnrageState(true, true, false, true, out bool mEnr2, out bool hEnr2);
Check(!mEnr2 && hEnr2, "Head enraged when mutant falls first.");
DarakDualBossPolicy.ComputeEnrageState(true, true, true, true, out bool mEnr3, out bool hEnr3);
Check(!mEnr3 && !hEnr3, "Neither enraged while both live.");
DarakDualBossPolicy.ComputeEnrageState(true, false, false, true, out bool mEnr4, out bool hEnr4);
Check(!mEnr4 && !hEnr4, "Enrage stays off when config disabled.");

// 6. Stat scaling math
long baseRaw = 100L * DarakDualBossPolicy.FpOne;
Check(DarakDualBossPolicy.ScaleHeadStatRaw(DarakDualBossPolicy.StatMaxHealth, baseRaw, 1.0f, 1.0f, false, false) == 400L * DarakDualBossPolicy.FpOne,
    "Normal head MaxHealth scales x4.0.");
Check(DarakDualBossPolicy.ScaleHeadStatRaw(DarakDualBossPolicy.StatMaxHealth, baseRaw, 1.5f, 1.0f, false, true) == 750L * DarakDualBossPolicy.FpOne,
    "Plague head MaxHealth scales x5.0 * 1.5 = x7.5.");
Check(DarakDualBossPolicy.ScaleHeadStatRaw(DarakDualBossPolicy.StatDamage, baseRaw, 1.0f, 1.0f, false, false) == 160L * DarakDualBossPolicy.FpOne,
    "Normal head Damage scales x1.6.");
Check(DarakDualBossPolicy.ScaleHeadStatRaw(DarakDualBossPolicy.StatDamage, baseRaw, 1.0f, 1.0f, true, false) == 184L * DarakDualBossPolicy.FpOne,
    "Enraged head Damage scales x1.6 * 1.15 = x1.84.");
Check(DarakDualBossPolicy.ScaleHeadStatRaw(DarakDualBossPolicy.StatPoiseDefense, baseRaw, 1.0f, 1.0f, false, false) == baseRaw + DarakDualBossPolicy.HeadPoiseDefenseBonusRaw,
    "Head PoiseDefense receives +1.0.");
Check(DarakDualBossPolicy.ScaleHeadStatRaw(DarakDualBossPolicy.StatPoiseDamage, baseRaw, 1.0f, 1.0f, false, false) == baseRaw + DarakDualBossPolicy.HeadPoiseDamageBonusRaw,
    "Head PoiseDamage receives +0.35.");
Check(DarakDualBossPolicy.ScaleHeadStatRaw(DarakDualBossPolicy.StatBuildupThresholdCoefficient, baseRaw, 1.0f, 1.0f, false, false) == 175L * DarakDualBossPolicy.FpOne,
    "Head BuildupThresholdCoefficient scales x1.75.");
Check(DarakDualBossPolicy.ScaleHeadStatRaw(999, baseRaw, 2.0f, 2.0f, true, true) == baseRaw,
    "Unlisted StatType passes through untouched.");
Check(DarakDualBossPolicy.ScaleMutantEnrageStatRaw(DarakDualBossPolicy.StatDamage, baseRaw, true) == 115L * DarakDualBossPolicy.FpOne,
    "Enraged mutant Damage scales +15%.");
Check(DarakDualBossPolicy.ScaleMutantEnrageStatRaw(DarakDualBossPolicy.StatMaxHealth, baseRaw, true) == baseRaw,
    "Enraged mutant MaxHealth does not change.");

// 7. Localized boss name (game UI Language enum + culture fallback)
Check(DarakDualBossPolicy.ResolveSeveredHeadBossNameForLanguage(DarakDualBossPolicy.GameLanguageSimplifiedChinese) == "颠覆者达拉克（残躯）",
    "Game language SimplifiedChinese resolves ZH-Hans severed-head name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossNameForLanguage(DarakDualBossPolicy.GameLanguageTraditionalChinese) == "顛覆者達拉克（殘軀）",
    "Game language TraditionalChinese resolves ZH-Hant severed-head name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossNameForLanguage(0) == "Falstead Darak (Severed)",
    "Game language English resolves EN severed-head name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossNameForSteamLanguage("schinese") == "颠覆者达拉克（残躯）", "Steam schinese resolves ZH-Hans name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossNameForSteamLanguage("tchinese") == "顛覆者達拉克（殘軀）", "Steam tchinese resolves ZH-Hant name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossNameForSteamLanguage("english") == null, "Steam english defers to enum/default EN.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossNameForSteamLanguage("") == null, "Empty Steam language returns null.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossName("zh-CN") == "颠覆者达拉克（残躯）", "Culture zh-CN resolves Simplified Chinese name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossName("zh-TW") == "顛覆者達拉克（殘軀）", "Culture zh-TW resolves Traditional Chinese name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossName("zh-Hant-HK") == "顛覆者達拉克（殘軀）", "Culture zh-Hant-HK resolves Traditional Chinese name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossName("en-US") == "Falstead Darak (Severed)", "Culture en-US resolves English name.");
Check(DarakDualBossPolicy.ResolveSeveredHeadBossName("") == "Falstead Darak (Severed)", "Empty culture falls back to English name.");

Console.WriteLine($"PASS: DarakDualBossTests ({passed}/{passed} assertions passed).");
