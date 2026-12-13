using System;
using System.Collections.Generic;
using System.IO;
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
    DarakDualBossPolicy.DarakMutantHeadSpawnActionGuid,
    DarakDualBossPolicy.DarakMutantHeadLeapAttackGuid,
    DarakDualBossPolicy.DarakMutantHeadSwipeAttackGuid,
    DarakDualBossPolicy.DarakHeadPoisonPuddleGuid,
    DarakDualBossPolicy.PlagueBearLaserPoisonPuddleViewDataGuid,
    DarakDualBossPolicy.DarakMutantCoordinatorGuid,
    DarakDualBossPolicy.DarakMutantPlagueCoordinatorGuid,
    DarakDualBossPolicy.NpcDarakMutantGuid,
    DarakDualBossPolicy.NpcDarakMutantPlagueSystemGuid,
    DarakDualBossPolicy.DarakMutantEntityDataGuid,
    DarakDualBossPolicy.DarakMutantCharCtrlDataGuid,
    DarakDualBossPolicy.TemplateBossControllerGuid,
};
Check(shippedGuids.All(g => g > 0L), "All shipped QDB GUIDs are positive.");
Check(shippedGuids.All(g => !DarakDualBossPolicy.IsDynamicExplicitGuid(g)), "Shipped QDB GUIDs do not have DynamicExplicit top bits.");

long[] privateGuids = DarakDualBossPolicy.AllPrivateDynamicGuids;
Check(privateGuids.Length == 4, "Exactly 4 private DynamicExplicit GUIDs (controller, npc, entityData, poisonPuddle).");
Check(DarakDualBossPolicy.PrivateHeadPoisonPuddleGuid == unchecked((long)0xC000543138330004UL),
    "PrivateHeadPoisonPuddleGuid matches 0xC000543138330004.");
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

// 1b. Head physics collider, DamageReceiver hitbox, culling bounds, and poison puddle invariants
Check(DarakDualBossPolicy.HeadCullingBoundsRaw == 30L * DarakDualBossPolicy.FpOne, "Head culling bounds match 30m boss extents.");
Check(DarakDualBossPolicy.HeadColliderRadiusRaw == 49152L, "Head physics cylinder radius is 0.75m (49152).");
Check(DarakDualBossPolicy.HeadColliderHeightRaw == 104858L, "Head physics cylinder height is 1.60m (104858).");
Check(DarakDualBossPolicy.HeadDamageReceiverRadiusRaw >= DarakDualBossPolicy.HeadColliderRadiusRaw, "Head DamageReceiver radius >= physics collider radius.");
Check(DarakDualBossPolicy.HeadDamageReceiverHeightRaw >= DarakDualBossPolicy.HeadColliderHeightRaw, "Head DamageReceiver height >= physics collider height.");
Check(DarakDualBossPolicy.LeapPoisonTerrainCheckMinYRaw == -131072L &&
      DarakDualBossPolicy.LeapPoisonTerrainCheckMaxYRaw == 65536L &&
      DarakDualBossPolicy.LeapPoisonTerrainCheckMinYRaw < 0L &&
      DarakDualBossPolicy.LeapPoisonTerrainCheckMaxYRaw > 0L,
    "Poison puddle TerrainCheckHeight follows Quantum convention X=-2.0 < 0 < Y=+1.0.");
Check(DarakDualBossPolicy.PlagueBearLaserPoisonPuddleViewDataGuid == 1585211975892662442L,
    "PlagueBearLaserPoisonPuddleViewDataGuid matches polished shipped Plague Boss puddle VFX.");
Check(DarakDualBossPolicy.HeadPoisonPuddleDamageRadiusRaw == 114688L, "Cloned poison puddle DamageRadius is 1.75m (114688).");
Check(DarakDualBossPolicy.DamageSchoolPlague == 7, "DamageSchool.Plague verified enum value is 7.");
Check(DarakDualBossPolicy.HeadMainCombatSpeedRaw == 0L, "Head MainCombatSpeed is 0 (zero deadLoop ice-skating).");
Check(DarakDualBossPolicy.HeadAcceptanceDistRaw >= 100L * DarakDualBossPolicy.FpOne, "Head AcceptanceDist >= 100m so BypassDecorator skips MoveToTask into OrientToTask.");
Check(DarakDualBossPolicy.HeadOrientBypassAngleRaw == 12L * DarakDualBossPolicy.FpOne, "Head OrientBypassAngle is 12 deg.");
Check(DarakDualBossPolicy.HeadOrientAcceptanceAngleRaw == 6L * DarakDualBossPolicy.FpOne, "Head OrientAcceptanceAngle is 6 deg.");

// 2. Head move specs & poison puddle window
Check(DarakDualBossPolicy.HeadMoves.Length == 2, "Head has 2 curated combat moves (leap + swipe).");
Check(DarakDualBossPolicy.HeadMoves[0].MinDistanceRaw == (long)(3.2 * DarakDualBossPolicy.FpOne), "Head leap minDistance is 3.2m.");
Check(DarakDualBossPolicy.HeadMoves[0].MaxDistanceRaw == 30L * DarakDualBossPolicy.FpOne, "Head leap maxDistance is 30.0m.");
Check(DarakDualBossPolicy.HeadMoves[0].MaxAngleDegRaw == 35L * DarakDualBossPolicy.FpOne, "Head leap maxAngle is 35 deg (orient in place before leaping).");
Check(DarakDualBossPolicy.HeadMoves[0].CooldownRaw == (long)(2.2 * DarakDualBossPolicy.FpOne), "Head leap cooldown is 2.2s.");
Check(DarakDualBossPolicy.HeadMoves[1].MinDistanceRaw == 0L, "Head swipe minDistance is 0.0m.");
Check(DarakDualBossPolicy.HeadMoves[1].MaxDistanceRaw == (long)(3.8 * DarakDualBossPolicy.FpOne), "Head swipe maxDistance is 3.8m.");
Check(DarakDualBossPolicy.HeadMoves[1].MaxAngleDegRaw == 55L * DarakDualBossPolicy.FpOne, "Head swipe maxAngle is 55 deg.");
Check(DarakDualBossPolicy.HeadMoves[1].CooldownRaw == (long)(1.6 * DarakDualBossPolicy.FpOne), "Head swipe cooldown is 1.6s.");
Check(DarakDualBossPolicy.HeadMoves.Select(m => m.ActionGuid).Distinct().Count() == 2, "Head move GUIDs are unique.");
foreach (var move in DarakDualBossPolicy.HeadMoves)
{
    Check(move.MaxDistanceRaw > move.MinDistanceRaw, $"{move.DebugName} maxDistance > minDistance.");
    Check(move.MaxAngleDegRaw > 0 && move.MaxAngleDegRaw <= 180 * DarakDualBossPolicy.FpOne, $"{move.DebugName} angle valid.");
    Check(move.CooldownRaw > 0 && move.WeightRaw > 0, $"{move.DebugName} cooldown & weight positive.");
}
Check(DarakDualBossPolicy.LeapPoisonSpawnFrame >= 60 && DarakDualBossPolicy.LeapPoisonSpawnFrame <= 68,
    "Poison puddle spawn frame aligns with leap landing active window (1.008s..1.117s @ 60fps).");
Check(DarakDualBossPolicy.LeapPoisonSpawnFrame > 0 &&
      DarakDualBossPolicy.LeapPoisonSpawnFrame < DarakDualBossPolicy.LeapPoisonUnspawnFrame &&
      DarakDualBossPolicy.LeapPoisonUnspawnFrame <= DarakDualBossPolicy.LeapClipMaxFrame,
    "Poison puddle spawn/unspawn window fits strictly within 2.48s leap clip.");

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
Check(DarakDualBossPolicy.ShouldTrimBossHudElements(true, 2, 1, true), "Trims ghost 2nd HUD bar in World Plague Outbreak after first kill.");
Check(!DarakDualBossPolicy.ShouldTrimBossHudElements(true, 2, 2, true), "Does not trim when both bosses are alive.");
Check(!DarakDualBossPolicy.ShouldTrimBossHudElements(true, 2, 1, false), "Does not trim when extra group is already inactive.");
Check(!DarakDualBossPolicy.ShouldTrimBossHudElements(false, 2, 1, true), "Does not trim non-coordinator zone strategies.");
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
