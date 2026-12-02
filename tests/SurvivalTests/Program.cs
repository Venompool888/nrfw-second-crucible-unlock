using System;
using System.Collections.Generic;
using System.Linq;
using Survival;

int passed = 0;

void Check(bool condition, string label)
{
    if (!condition) throw new Exception("FAIL: " + label);
    ++passed;
}

void CheckFloat(float actual, float expected, string label, float eps = 1e-4f)
{
    if (MathF.Abs(actual - expected) > eps)
        throw new Exception($"FAIL: {label} (expected={expected}, actual={actual})");
    ++passed;
}

// 1. Safety iron law: default enabled MUST be false so normal saves are never touched.
var safeDefault = SurvivalPolicy.CreateSafeDefaultSettings();
Check(!safeDefault.Enabled, "Default settings must have Enabled == false");
Check(safeDefault.SurvivalRealmName == string.Empty, "Default realm filter is empty");
Check(!SurvivalPolicy.ShouldActivateSession(safeDefault, isOffline: true, realmName: "TestRealm", out string defaultReason),
    "Safe default refuses activation even on offline realm");
Check(defaultReason == "disabled_by_config", "Safe default refusal reason is disabled_by_config");
Check(!SurvivalPolicy.ShouldActivateSession(null, isOffline: true, realmName: "TestRealm", out string nullReason),
    "Null settings refuses activation");
Check(nullReason == "disabled_by_config", "Null settings refusal reason is disabled_by_config");

// 2. Single-player & realm filter safety checks (positive + counterexamples).
var optedIn = SurvivalPolicy.CreateSafeDefaultSettings() with { Enabled = true };
Check(SurvivalPolicy.ShouldActivateSession(optedIn, isOffline: true, realmName: "SurvivalTestA", out string actReason),
    "Enabled + offline + empty realm filter activates");
Check(actReason == "activated", "Activation reason is activated");
Check(!SurvivalPolicy.ShouldActivateSession(optedIn, isOffline: false, realmName: "SurvivalTestA", out string onlineReason),
    "Counterexample: online session MUST be rejected");
Check(onlineReason == "online_or_unknown_session_blocked", "Online refusal reason recorded");
Check(!SurvivalPolicy.ShouldActivateSession(optedIn, isOffline: null, realmName: "SurvivalTestA", out string unknownReason),
    "Counterexample: unknown offline state MUST be rejected");
Check(unknownReason == "online_or_unknown_session_blocked", "Unknown offline refusal reason recorded");

optedIn = optedIn with { SurvivalRealmName = "  Hardcore_Test  " };
var filtered = optedIn.CloneSanitized();
Check(filtered.SurvivalRealmName == "Hardcore_Test", "Realm filter trims leading/trailing spaces");
Check(SurvivalPolicy.ShouldActivateSession(filtered, isOffline: true, realmName: "hardcore_test", out _),
    "Realm filter matches case-insensitively");
Check(SurvivalPolicy.ShouldActivateSession(filtered, isOffline: true, realmName: " Hardcore_Test ", out _),
    "Realm filter trims runtime realm name");
Check(!SurvivalPolicy.ShouldActivateSession(filtered, isOffline: true, realmName: "MainNormalRealm", out string mismatchReason),
    "Counterexample: non-matching main realm MUST NOT activate");
Check(mismatchReason == "realm_name_mismatch", "Mismatch refusal reason recorded");
Check(!SurvivalPolicy.ShouldActivateSession(filtered, isOffline: true, realmName: "", out _),
    "Counterexample: empty realm name fails when realm filter is set");

// 3. Official 264B resources.assets PathID 3364 baseline verification.
Check(SurvivalBaseline.OfficialAssetBytes == 264, "Official SurvivalModeConfig asset is 264 bytes");
Check(SurvivalBaseline.OfficialAssetPathId == 3364L, "Official SurvivalModeConfig PathID is 3364");
Check(SurvivalBaseline.ActivateHungerSystem, "Baseline activates hunger system");
CheckFloat(SurvivalBaseline.MaxHungerCapacity, 300.0f, "Baseline max hunger is 300");
CheckFloat(SurvivalBaseline.HungerDecayRate, 0.5f, "Baseline hunger decay is 0.5/s");
CheckFloat(SurvivalBaseline.StarvationThreshold, 10.0f, "Baseline starvation threshold is 10");
CheckFloat(SurvivalBaseline.StarvationDamageRate, 5.0f, "Baseline starvation damage is 5/s");
CheckFloat(SurvivalBaseline.CombatHungerMultiplier, 0.0f, "Baseline combat multiplier is 0");
CheckFloat(SurvivalBaseline.MovementHungerMultiplier, 0.0f, "Baseline movement multiplier is 0");
CheckFloat(SurvivalBaseline.RestingHungerMultiplier, 0.5f, "Baseline resting multiplier is 0.5");
CheckFloat(SurvivalBaseline.RespawnHungerRefillFraction, 0.25f, "Baseline respawn refill fraction is 0.25");
Check(SurvivalBaseline.ActivateTimeOfDayImmediately, "Baseline activates time-of-day immediately");
CheckFloat(SurvivalBaseline.StartTimeOfDay, 5.0f, "Baseline start time of day is 5:00");
Check(!SurvivalBaseline.EnablePermadeath, "Baseline permadeath is false");
Check(SurvivalBaseline.EnableLimitedRespawn, "Baseline limited respawn is true");
Check(SurvivalBaseline.MaxRespawnAttempts == 3, "Baseline max respawn attempts is 3");
Check(SurvivalBaseline.DropInventoryOnDeath, "Baseline drops inventory on death");
Check(SurvivalBaseline.OneChanceDeathBag, "Baseline uses one-chance death bag");
Check(!SurvivalBaseline.DisableWhispers, "Baseline keeps whispers enabled");
Check(SurvivalBaseline.DisablePreplacedBonfires, "Baseline disables preplaced bonfires");
Check(!SurvivalBaseline.AutoOpenStoryTimelines, "Baseline auto-open story timelines is false");
CheckFloat(SurvivalBaseline.SurvivalPlacementPrecision, 0.5f, "Baseline placement precision is 0.5");
Check(SurvivalBaseline.ProgressAdjustDanger, "Baseline adjusts danger dynamically");
Check(SurvivalBaseline.ProgressUpdateSeconds == 10, "Baseline danger update interval is 10s");
Check(SurvivalBaseline.ProgressFullRampMinutes == 120, "Baseline danger full ramp is 120m");
Check(SurvivalBaseline.ProgressMaxDangerBump == 3, "Baseline danger max bump is +3");
Check(SurvivalBaseline.FactionProgressionEnabled, "Baseline enables faction progression");
Check(SurvivalBaseline.FactionRotationMinutes == 5, "Baseline faction rotation is 5m");
Check(SurvivalBaseline.FactionRotateOnlyWhenFogged, "Baseline rotates factions only when fogged");
Check(SurvivalBaseline.DisableSafeHavensInSurvival, "Baseline disables safe havens");
Check(SurvivalBaseline.EnableQuestStateProgression, "Baseline enables quest state progression");

// Official 6 quest state thresholds (Lv 6 / 15 / 15 / 24 / 24 / 26).
Check(SurvivalBaseline.QuestStateThresholds.Length == 6, "Exactly 6 official quest thresholds");
int[] expectedLevels = { 6, 15, 15, 24, 24, 26 };
long[] expectedQuestIds =
{
    2344511009826408226L,
    4388173644832162255L,
    2147998074007696596L,
    3228468299284194153L,
    2830529973870807155L,
    3723036162959996460L,
};
Check(SurvivalBaseline.QuestStateThresholds.Select(q => q.QuestAssetId).Distinct().Count() == 6,
    "All 6 official quest asset IDs are unique");
for (int i = 0; i < 6; ++i)
{
    Check(SurvivalBaseline.QuestStateThresholds[i].QuestAssetId == expectedQuestIds[i], $"Quest threshold [{i}] AssetId matches");
    Check(SurvivalBaseline.QuestStateThresholds[i].MinAverageLevel == expectedLevels[i], $"Quest threshold [{i}] MinAverageLevel matches");
    Check(SurvivalBaseline.QuestStateThresholds[i].QuestAssetId > 0, $"Quest threshold [{i}] AssetId is positive");
}

// 4. Custom settings sanitization & clamping (including extreme / NaN / Infinity counterexamples).
var wild = new SurvivalSettings
{
    Enabled = true,
    EnableHunger = true,
    EnableStarvationDamage = true,
    MaxHunger = -50f,
    HungerDecayPerSecond = float.NaN,
    StarvationThreshold = 999f,
    StarvationDamagePerSecond = float.PositiveInfinity,
    CombatHungerMultiplier = -2f,
    MovementHungerMultiplier = 99f,
    RestingHungerMultiplier = float.NegativeInfinity,
    RespawnHungerRefillFraction = 3.5f,
    StartTimeOfDay = 48f,
    MaxRespawnAttempts = -7,
    PlacementPrecision = 0.0001f,
    DangerUpdateSeconds = 0,
    DangerFullRampMinutes = 99999,
    DangerMaxBump = 999,
    FactionRotationMinutes = -10,
    HudToggleVk = 0x00,
};
var clamped = wild.CloneSanitized();
CheckFloat(clamped.MaxHunger, 10f, "Negative max hunger clamps to 10");
CheckFloat(clamped.HungerDecayPerSecond, SurvivalBaseline.HungerDecayRate, "NaN hunger decay falls back to official 0.5");
CheckFloat(clamped.StarvationThreshold, 10f, "Starvation threshold clamps to sanitized maxHunger");
CheckFloat(clamped.StarvationDamagePerSecond, SurvivalBaseline.StarvationDamageRate, "Infinity starvation damage falls back to 5.0");
CheckFloat(clamped.CombatHungerMultiplier, 0f, "Negative combat multiplier clamps to 0");
CheckFloat(clamped.MovementHungerMultiplier, 10f, "Huge movement multiplier clamps to 10");
CheckFloat(clamped.RestingHungerMultiplier, SurvivalBaseline.RestingHungerMultiplier, "NegInfinity resting multiplier falls back to 0.5");
CheckFloat(clamped.RespawnHungerRefillFraction, 1f, "Refill fraction > 1 clamps to 1");
CheckFloat(clamped.StartTimeOfDay, 24f, "Start time > 24 clamps to 24");
Check(clamped.MaxRespawnAttempts == 0, "Negative respawn attempts clamps to 0");
CheckFloat(clamped.PlacementPrecision, 0.05f, "Tiny placement precision clamps to 0.05");
Check(clamped.DangerUpdateSeconds == 1, "Zero danger update seconds clamps to 1");
Check(clamped.DangerFullRampMinutes == 1440, "Excessive danger ramp clamps to 1440");
Check(clamped.DangerMaxBump == 20, "Excessive danger bump clamps to 20");
Check(clamped.FactionRotationMinutes == 1, "Negative faction rotation clamps to 1");
Check(clamped.HudToggleVk == SurvivalPolicy.DefaultHudToggleVk, "Invalid VK 0x00 falls back to F6 (0x75)");

// Effective decay/damage toggles.
var noStarve = new SurvivalSettings { EnableHunger = true, EnableStarvationDamage = false }.CloneSanitized();
CheckFloat(noStarve.EffectiveHungerDecayPerSecond, 0.5f, "Starvation off keeps hunger decay active");
CheckFloat(noStarve.EffectiveStarvationDamagePerSecond, 0f, "Starvation off zeroes starvation damage");
var noHunger = new SurvivalSettings { EnableHunger = false, EnableStarvationDamage = true }.CloneSanitized();
CheckFloat(noHunger.EffectiveHungerDecayPerSecond, 0f, "Hunger off zeroes hunger decay");
CheckFloat(noHunger.EffectiveStarvationDamagePerSecond, 0f, "Hunger off also zeroes starvation damage");

// 5. Missing Quantum system deduplication.
Check(SurvivalPolicy.FindMissingSystems(Array.Empty<string>()).SequenceEqual(
    new[] { "SurvivalProgressionSystem", "SurvivalQuestProgressionSystem" }),
    "Empty system list reports both unregistered survival systems");
Check(SurvivalPolicy.FindMissingSystems(new[] { "SurvivalHungerSystem", "SurvivalProgressionSystem" }).SequenceEqual(
    new[] { "SurvivalQuestProgressionSystem" }),
    "Partial list reports only SurvivalQuestProgressionSystem");
Check(SurvivalPolicy.FindMissingSystems(new[] { "SurvivalProgressionSystem", "SurvivalQuestProgressionSystem", "SurvivalProgressionSystem" }).Length == 0,
    "Both present (with duplicates) reports 0 missing systems");
Check(SurvivalPolicy.FindMissingSystems(null).Length == 2,
    "Null system list safely reports both missing systems");

// 6. Hotkey edge detector with focus gate.
var hk = new HotkeyEdgeState();
Check(!hk.Step(isWindowFocused: false, isKeyDown: true), "Unfocused key press does not trigger");
Check(hk.Step(isWindowFocused: true, isKeyDown: true), "Focused rising edge triggers once");
Check(!hk.Step(isWindowFocused: true, isKeyDown: true), "Held key does not re-trigger");
Check(!hk.Step(isWindowFocused: false, isKeyDown: true), "Focus loss resets edge state without triggering");
Check(hk.Step(isWindowFocused: true, isKeyDown: true), "Refocus + fresh press triggers cleanly");
Check(!hk.Step(isWindowFocused: true, isKeyDown: false), "Key release does not trigger");
Check(hk.Step(isWindowFocused: true, isKeyDown: true), "Second rising edge triggers");

hk.Reset();
Check(!hk.StepBare(true, true) && !hk.StepBare(true, false) && hk.StepBare(true, true), "New session requires release before first bare press");
Check(!hk.StepBare(false, true) && !hk.StepBare(true, true), "Dropping modifiers or regaining focus with F6 held is not a bare press");
bool pendingPref = false, reported = false;
Check(!SurvivalPolicy.SavePreferences(() => { pendingPref = true; throw new IOException(); }, () => pendingPref = false, e => reported = true) && !pendingPref && reported, "Save failure rolls back and cannot produce success notice");
Check(SurvivalPolicy.SavePreferences(() => pendingPref = true, () => pendingPref = false, e => throw e) && pendingPref, "Successful save is retained");

// 7. HUD formatting & boundary cases.
CheckFloat(SurvivalPolicy.ComputeHungerFraction(150f, 300f), 0.5f, "Half hunger fraction is 0.5");
CheckFloat(SurvivalPolicy.ComputeHungerFraction(-10f, 300f), 0f, "Negative hunger fraction clamps to 0");
CheckFloat(SurvivalPolicy.ComputeHungerFraction(450f, 300f), 1f, "Overflow hunger fraction clamps to 1");
CheckFloat(SurvivalPolicy.ComputeHungerFraction(100f, 0f), 0f, "Zero max hunger safely returns 0");
CheckFloat(SurvivalPolicy.ComputeHungerFraction(float.NaN, 300f), 0f, "NaN hunger safely returns 0");
Check(SurvivalPolicy.RemainingRespawns(3, 0) == 3, "0 deaths leaves 3 respawns");
Check(SurvivalPolicy.RemainingRespawns(3, 2) == 1, "2 deaths leaves 1 respawn");
Check(SurvivalPolicy.RemainingRespawns(3, 5) == 0, "Excess deaths clamp remaining respawns to 0");
Check(SurvivalPolicy.RemainingRespawns(-2, -1) == 0, "Negative respawn inputs clamp safely to 0");

var normalSnap = new SurvivalHudSnapshot(
    sessionActive: true, hasBoundHero: true, hungerEnabled: true, hasHungerComponent: true, hungerInitialized: true,
    currentHunger: 240f, maxHunger: 300f, starvationThreshold: 10f,
    permadeathEnabled: false, limitedRespawnEnabled: true, maxRespawnAttempts: 3, deathsUsed: 1,
    hasDangerInfo: true, currentDangerLevel: 4, baseDangerLevel: 2, maxDangerLevel: 5,
    regionName: "OrbanGlades", realmName: "SurvivalTest");
Check(!SurvivalPolicy.IsStarving(normalSnap), "240/300 hunger is not starving");
Check(SurvivalPolicy.FormatHeaderLine(normalSnap) == "SURVIVAL · SurvivalTest  [F6]", "Header formats realm name and hotkey");
Check(SurvivalPolicy.FormatHungerLine(normalSnap) == "Hunger: 240/300 (80%)", "Normal hunger line formats cleanly");
Check(SurvivalPolicy.FormatRespawnLine(normalSnap) == "Respawns: 2/3", "Limited respawn line shows remaining/max");
Check(SurvivalPolicy.FormatDangerLine(normalSnap) == "Danger: Lv 4 (Base 2, Max 5) · OrbanGlades", "Danger line shows level, bounds, region");

var starvingSnap = new SurvivalHudSnapshot(
    sessionActive: true, hasBoundHero: true, hungerEnabled: true, hasHungerComponent: true, hungerInitialized: true,
    currentHunger: 8f, maxHunger: 300f, starvationThreshold: 10f,
    permadeathEnabled: false, limitedRespawnEnabled: true, maxRespawnAttempts: 3, deathsUsed: 3,
    hasDangerInfo: false, currentDangerLevel: 0, baseDangerLevel: 0, maxDangerLevel: 0,
    regionName: "", realmName: "");
Check(SurvivalPolicy.IsStarving(starvingSnap), "8/300 hunger (<= 10) triggers starving");
Check(SurvivalPolicy.FormatHeaderLine(starvingSnap) == "SURVIVAL MODE  [F6]", "Header without realm uses default title");
Check(SurvivalPolicy.FormatHungerLine(starvingSnap) == "Hunger: 8/300 (3%) [STARVING]", "Starving line includes [STARVING]");
Check(SurvivalPolicy.FormatRespawnLine(starvingSnap) == "Respawns: 0/3 [LIMIT]", "Exhausted respawns include [LIMIT]");
Check(SurvivalPolicy.FormatDangerLine(starvingSnap) == "Danger: --", "Missing danger node renders fallback");

var permadeathOffHungerSnap = new SurvivalHudSnapshot(
    sessionActive: true, hasBoundHero: true, hungerEnabled: false, hasHungerComponent: false, hungerInitialized: false,
    currentHunger: 0f, maxHunger: 0f, starvationThreshold: 10f,
    permadeathEnabled: true, limitedRespawnEnabled: true, maxRespawnAttempts: 3, deathsUsed: 0,
    hasDangerInfo: false, currentDangerLevel: 0, baseDangerLevel: 0, maxDangerLevel: 0,
    regionName: "", realmName: "");
Check(!SurvivalPolicy.IsStarving(permadeathOffHungerSnap), "Hunger off is never starving");
Check(SurvivalPolicy.FormatHungerLine(permadeathOffHungerSnap) == "Hunger: OFF", "Hunger off renders Hunger: OFF");
Check(SurvivalPolicy.FormatRespawnLine(permadeathOffHungerSnap) == "Respawns: PERMADEATH", "Permadeath takes display precedence");

var syncingUnlimitedSnap = new SurvivalHudSnapshot(
    sessionActive: true, hasBoundHero: true, hungerEnabled: true, hasHungerComponent: false, hungerInitialized: false,
    currentHunger: 0f, maxHunger: 300f, starvationThreshold: 10f,
    permadeathEnabled: false, limitedRespawnEnabled: false, maxRespawnAttempts: 3, deathsUsed: 0,
    hasDangerInfo: true, currentDangerLevel: 2, baseDangerLevel: 1, maxDangerLevel: 4,
    regionName: "VeryLongRegionNameExceedingTwentyFourCharacters", realmName: "VeryLongRealmNameExceedingTwentyChars");
Check(SurvivalPolicy.FormatHungerLine(syncingUnlimitedSnap) == "Hunger: Syncing...", "Missing hunger component shows Syncing...");
Check(SurvivalPolicy.FormatRespawnLine(syncingUnlimitedSnap) == "Respawns: Unlimited", "Unlimited respawn renders Unlimited");
Check(SurvivalPolicy.FormatDangerLine(syncingUnlimitedSnap).EndsWith(" · VeryLongRegionNameExceed"), "Long region name truncates to 24 chars");
Check(SurvivalPolicy.FormatHeaderLine(syncingUnlimitedSnap) == "SURVIVAL · VeryLongRealmNameExc  [F6]", "Long realm name truncates to 20 chars");

// 8. Version & hook plan sanity checks.
Check(SurvivalPolicy.Version == "0.1.0-combo.20261203-1", "Branch test version follows 0.1.0-combo.20261203-1 convention");
Check(SurvivalPolicy.PublicBuildId == "22928553", "Targets public build 22928553");
Check(SurvivalHookPlan.Hooks.Length == 8, "Hook plan includes the scoped config accessor");
Check(SurvivalHookPlan.RequiredApiMethods.Length == 15, "All required native API contracts are present");
Check(SurvivalPolicy.ShouldShowHud(true, true, true) && !SurvivalPolicy.ShouldShowHud(false, true, true) && !SurvivalPolicy.ShouldShowHud(true, false, true) && !SurvivalPolicy.ShouldShowHud(true, true, false), "HUD only in active, visible, bound session");
Check(SurvivalPolicy.MatchesRequest(1, 1, 8, 8), "Current generation and hero accepted");
Check(!SurvivalPolicy.MatchesRequest(1, 2, 8, 8), "Recycled hero in second generation rejected");
Check(!SurvivalPolicy.MatchesRequest(1, 1, 4, 8) && !SurvivalPolicy.MatchesRequest(1, 1, 0, 0), "Changed and unbound heroes rejected");
var budget = new SurvivalFaultBudget();
var ex = new InvalidOperationException("fault");
Check(budget.Failure("test", ex, 0, 3).Contains(ex.ToString()), "First fault has full exception");
Check(budget.Failure("test", ex, 1, 3) == null, "Repeated fault suppressed");
budget.Success();
Check(budget.Failure("test", ex, 10000, 3).Contains("suppressed=2") && !budget.Disabled, "Intermittent faults summarized, not fused");
budget.Failure("test", ex, 10001, 3);
Check(budget.Failure("test", ex, 10002, 3).Contains("DISABLED") && budget.Failure("test", ex, 10003, 3) == null, "Consecutive faults disable once");
Check(SurvivalHookPlan.NativeLayouts.Length == 8, "Hook plan declares all 8 native layout assertions");
Check(SurvivalHookPlan.RequiredRuntimeConfigUserProperties.Length == 28, "Hook plan declares all 28 RuntimeConfigUserData.Survival* properties");

Console.WriteLine($"PASS: SurvivalTests ({passed} assertions passed, including safety/boundary counterexamples).");
