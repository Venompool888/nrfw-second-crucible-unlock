using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using WorldEvents;

int passed = 0;
int failed = 0;

void Expect(bool condition, string name)
{
    if (condition)
    {
        passed++;
    }
    else
    {
        failed++;
        Console.WriteLine("FAIL: " + name);
    }
}

void ExpectThrows<TException>(Action action, string name) where TException : Exception
{
    try
    {
        action();
        failed++;
        Console.WriteLine("FAIL (no exception): " + name);
    }
    catch (TException)
    {
        passed++;
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FAIL (wrong exception {ex.GetType().Name}): {name}");
    }
}

// 1. Version, metadata, and safe vanilla defaults
Expect(WorldEventsPolicy.Version == "0.1.0-combo.20261203-1", "version follows 0.1.0-combo.20261203-1 convention");
Expect(WorldEventsPolicy.ExpectedBuildId == "22928553", "targets public build 22928553");
Expect(WorldEventsPolicy.PreferenceCategory == "NRFWWorldEvents", "preference category is NRFWWorldEvents");
Expect(WorldEventsPolicy.VkControl == 0x11 && WorldEventsPolicy.VkF9 == 0x78, "hotkey is Ctrl+F9");

var def = new WorldEventsConfig();
Expect(def.EnableDirector, "default EnableDirector is true");
Expect(!def.PanelOpenOnStart, "default PanelOpenOnStart is false");
Expect(!def.DifficultyOverrideEnabled, "default DifficultyOverrideEnabled is false");
Expect(def.RealmDifficulty == 1, "default RealmDifficulty is MediumPathOfCinders (1)");
Expect(Math.Abs(def.XpMultiplier - 1.0f) < 1e-6f, "default XpMultiplier is 1.0x");
Expect(Math.Abs(def.LootCountMultiplier - 1.0f) < 1e-6f, "default LootCountMultiplier is 1.0x");
Expect(def.EventSpawnTags == "", "default EventSpawnTags is empty");
Expect(Math.Abs(def.TimeSpeedMultiplier - 1.0f) < 1e-6f, "default TimeSpeedMultiplier is 1.0x");
Expect(!def.FreezeTime, "default FreezeTime is false");
Expect(!def.WeatherOverrideEnabled, "default WeatherOverrideEnabled is false");
Expect(def.WeatherPresetId == "default", "default WeatherPresetId is default");
Expect(!def.EnableDeathItemDrop, "default EnableDeathItemDrop is false");
Expect(!def.DestroyBrokenTools, "default DestroyBrokenTools is false");
Expect(!def.DisableHitReactions, "default DisableHitReactions is false");
Expect(!def.AllowNegativeStamina, "default AllowNegativeStamina is false");

// ResetToVanilla restores mutated config cleanly
def.DifficultyOverrideEnabled = true;
def.RealmDifficulty = 2;
def.XpMultiplier = 3.5f;
def.LootCountMultiplier = 2.0f;
def.EventSpawnTags = "winter,halloween";
def.TimeSpeedMultiplier = 8.0f;
def.FreezeTime = true;
def.WeatherOverrideEnabled = true;
def.WeatherPresetId = "weather_thunderstorm";
def.EnableDeathItemDrop = true;
def.DestroyBrokenTools = true;
def.DisableHitReactions = true;
def.AllowNegativeStamina = true;
def.ResetToVanilla();
Expect(!def.DifficultyOverrideEnabled && def.RealmDifficulty == 1, "ResetToVanilla resets difficulty");
Expect(WorldEventsPolicy.IsVanillaMultiplier(def.XpMultiplier), "ResetToVanilla resets XP multiplier");
Expect(WorldEventsPolicy.IsVanillaMultiplier(def.LootCountMultiplier), "ResetToVanilla resets loot multiplier");
Expect(def.EventSpawnTags == "", "ResetToVanilla clears spawn tags");
Expect(WorldEventsPolicy.IsVanillaTimeSpeed(def.TimeSpeedMultiplier, def.FreezeTime), "ResetToVanilla resets time speed");
Expect(!def.WeatherOverrideEnabled && def.WeatherPresetId == "default", "ResetToVanilla resets weather");
Expect(!def.EnableDeathItemDrop && !def.DestroyBrokenTools && !def.DisableHitReactions && !def.AllowNegativeStamina, "ResetToVanilla disables all hardcore switches");

// 2. Multiplier & difficulty clamping (including counterexamples: NaN, Infinity, negative, overflow)
Expect(WorldEventsPolicy.ClampRealmDifficulty(-5) == 0, "difficulty clamps below min to 0");
Expect(WorldEventsPolicy.ClampRealmDifficulty(0) == 0, "difficulty 0 preserved");
Expect(WorldEventsPolicy.ClampRealmDifficulty(1) == 1, "difficulty 1 preserved");
Expect(WorldEventsPolicy.ClampRealmDifficulty(2) == 2, "difficulty 2 preserved");
Expect(WorldEventsPolicy.ClampRealmDifficulty(99) == 2, "difficulty clamps above max to 2");

Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(-10f) - 0.25f) < 1e-5f, "negative multiplier clamps to 0.25x");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(0.0f) - 0.25f) < 1e-5f, "zero multiplier clamps to 0.25x");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(0.25f) - 0.25f) < 1e-5f, "0.25x preserved");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(2.75f) - 2.75f) < 1e-5f, "2.75x preserved");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(5.0f) - 5.0f) < 1e-5f, "5.0x preserved");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(12.5f) - 5.0f) < 1e-5f, "overflow multiplier clamps to 5.0x");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(float.NaN) - 1.0f) < 1e-5f, "NaN multiplier falls back to 1.0x");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(float.PositiveInfinity) - 1.0f) < 1e-5f, "+Inf multiplier falls back to 1.0x");
Expect(Math.Abs(WorldEventsPolicy.ClampMultiplier(float.NegativeInfinity) - 1.0f) < 1e-5f, "-Inf multiplier falls back to 1.0x");

Expect(WorldEventsPolicy.IsVanillaMultiplier(1.0f), "1.0f is vanilla multiplier");
Expect(!WorldEventsPolicy.IsVanillaMultiplier(1.25f), "1.25f is NOT vanilla multiplier");
Expect(!WorldEventsPolicy.IsVanillaMultiplier(0.5f), "0.5f is NOT vanilla multiplier");
Expect(WorldEventsPolicy.ToCalendarIntXpMultiplier(0.25f) == 1, "calendar int multiplier floors at 1");
Expect(WorldEventsPolicy.ToCalendarIntXpMultiplier(1.5f) == 2, "calendar int multiplier rounds 1.5 -> 2");
Expect(WorldEventsPolicy.ToCalendarIntXpMultiplier(5.0f) == 5, "calendar int multiplier caps at 5");
Expect(WorldEventsPolicy.ToCalendarIntXpMultiplier(99f) == 5, "calendar int multiplier clamps overflow to 5");

// 3. Fixed-point scaling math
long fp100 = 100L * WorldEventsPolicy.FpOneRaw;
Expect(WorldEventsPolicy.ScaleFixedPointRaw(fp100, 1.0f) == fp100, "1.0x FP scaling is exact identity");
Expect(WorldEventsPolicy.ScaleFixedPointRaw(fp100, 2.0f) == 200L * WorldEventsPolicy.FpOneRaw, "2.0x FP scaling doubles exact raw");
Expect(WorldEventsPolicy.ScaleFixedPointRaw(fp100, 0.25f) == 25L * WorldEventsPolicy.FpOneRaw, "0.25x FP scaling quarters exact raw");
Expect(WorldEventsPolicy.ScaleFixedPointRaw(0L, 5.0f) == 0L, "zero raw XP remains 0");
Expect(WorldEventsPolicy.ScaleFixedPointRaw(-10L, 5.0f) == -10L, "negative raw value untouched");
Expect(WorldEventsPolicy.ScaleFixedPointRaw(1L, 0.25f) == 1L, "minimal positive raw value never truncates to 0");

// 4. Time speed clamping & clock jump / formatting
Expect(Math.Abs(WorldEventsPolicy.ClampTimeSpeedMultiplier(-2f) - 0.0f) < 1e-5f, "negative time speed clamps to 0");
Expect(Math.Abs(WorldEventsPolicy.ClampTimeSpeedMultiplier(25f) - 20.0f) < 1e-5f, "overflow time speed clamps to 20x");
Expect(Math.Abs(WorldEventsPolicy.ClampTimeSpeedMultiplier(float.NaN) - 1.0f) < 1e-5f, "NaN time speed falls back to 1.0x");
Expect(WorldEventsPolicy.ScaleSpeedFixedPointRaw(WorldEventsPolicy.FpOneRaw, 5.0f, true) == 0L, "FreezeTime forces speed raw to 0");
Expect(WorldEventsPolicy.ScaleSpeedFixedPointRaw(WorldEventsPolicy.FpOneRaw, 0.0f, false) == 0L, "0x speed returns 0 raw");
Expect(WorldEventsPolicy.ScaleSpeedFixedPointRaw(WorldEventsPolicy.FpOneRaw, 1.0f, false) == WorldEventsPolicy.FpOneRaw, "1x speed preserves baseline raw");
Expect(WorldEventsPolicy.ScaleSpeedFixedPointRaw(WorldEventsPolicy.FpOneRaw, 4.0f, false) == 4L * WorldEventsPolicy.FpOneRaw, "4x speed multiplies baseline raw");
Expect(!WorldEventsPolicy.IsVanillaTimeSpeed(1.0f, true), "FreezeTime=true is NOT vanilla time speed");

double dawnT = WorldEventsPolicy.ComputeClockTarget(ClockJumpTarget.Dawn, 5.0, 8.0, 18.0, 21.0, 24.0);
double noonT = WorldEventsPolicy.ComputeClockTarget(ClockJumpTarget.Noon, 5.0, 8.0, 18.0, 21.0, 24.0);
double duskT = WorldEventsPolicy.ComputeClockTarget(ClockJumpTarget.Dusk, 5.0, 8.0, 18.0, 21.0, 24.0);
double midT = WorldEventsPolicy.ComputeClockTarget(ClockJumpTarget.Midnight, 5.0, 8.0, 18.0, 21.0, 24.0);
Expect(dawnT > 5.0 && dawnT < 6.0, "Dawn jump lands cleanly inside Dawn window");
Expect(Math.Abs(noonT - 13.0) < 1e-6, "Noon jump lands at midpoint of Day..Dusk (13.0)");
Expect(duskT > 18.0 && duskT < 19.0, "Dusk jump lands cleanly inside Dusk window");
Expect(Math.Abs(midT - 1.0) < 1e-6, "Midnight jump wraps across 24h cleanly (midpoint of 21..5 = 1.0)");
Expect(WorldEventsPolicy.FormatClock24(12.5, 24.0) == "12:30", "FormatClock24 formats 12.5/24 as 12:30");
Expect(WorldEventsPolicy.FormatClock24(0.0, 24.0) == "00:00", "FormatClock24 formats 0/24 as 00:00");
Expect(WorldEventsPolicy.FormatClock24(-6.0, 24.0) == "18:00", "FormatClock24 wraps negative values cleanly");
Expect(WorldEventsPolicy.FormatClock24(10.0, 0.0) == "--:--", "FormatClock24 rejects zero range");
Expect(WorldEventsPolicy.FormatClock24(double.NaN, 24.0) == "--:--", "FormatClock24 rejects NaN");

// 5. Weather & QDB Preset Catalog Integrity (GUID uniqueness, non-empty names, valid bounds)
Expect(WorldEventsPolicy.WeatherPresets.Length == 20, "20 total weather presets (1 default + 8 direct + 11 QDB)");
var presetIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var qdbGuids = new HashSet<long>();
int directCount = 0, qdbCount = 0, defaultCount = 0;
foreach (var p in WorldEventsPolicy.WeatherPresets)
{
    Expect(!string.IsNullOrWhiteSpace(p.Id), $"preset id non-empty: {p.Id}");
    Expect(!string.IsNullOrWhiteSpace(p.DisplayName), $"preset display name non-empty: {p.Id}");
    Expect(presetIds.Add(p.Id), $"preset id unique: {p.Id}");
    Expect(p.WeatherTypeValue >= 0 && p.WeatherTypeValue <= 7, $"preset weather type valid 0..7: {p.Id}");
    Expect(p.WindStrength >= 0f && p.WindStrength <= 1f && p.Fogginess >= 0f && p.Fogginess <= 1f &&
           p.Precipitation >= 0f && p.Precipitation <= 1f && p.CloudCover >= 0f && p.CloudCover <= 1f &&
           p.Thunderness >= 0f && p.Thunderness <= 1f && p.Plagued >= 0f && p.Plagued <= 1f,
           $"preset snapshot values in 0..1: {p.Id}");

    if (p.Kind == WeatherPresetKind.RegionDefault)
    {
        defaultCount++;
        Expect(p.QdbAssetGuid == 0L, "RegionDefault has 0 QDB GUID");
    }
    else if (p.Kind == WeatherPresetKind.DirectWeather)
    {
        directCount++;
        Expect(p.QdbAssetGuid == 0L, $"DirectWeather has 0 QDB GUID: {p.Id}");
    }
    else if (p.Kind == WeatherPresetKind.QdbTimeOfDayPreset)
    {
        qdbCount++;
        Expect(p.QdbAssetGuid > 0L, $"QdbTimeOfDayPreset has positive GUID: {p.Id}");
        Expect(qdbGuids.Add(p.QdbAssetGuid), $"QdbTimeOfDayPreset GUID unique: {p.QdbAssetGuid}");
    }
}
Expect(defaultCount == 1 && directCount == 8 && qdbCount == 11, "preset breakdown is 1 default + 8 direct + 11 QDB");
Expect(WorldEventsPolicy.NormalizeWeatherPresetId("nonexistent_weather") == "default", "unknown preset id falls back to default");
Expect(WorldEventsPolicy.NormalizeWeatherPresetId("  WEATHER_FOG ") == "weather_fog", "preset id lookup is case-insensitive & trimmed");

var ambienceGuids = new HashSet<long>();
Expect(WorldEventsPolicy.VerifiedAmbienceStates.Length == 5, "5 verified baseline AmbienceState references");
foreach (var a in WorldEventsPolicy.VerifiedAmbienceStates)
{
    Expect(!string.IsNullOrWhiteSpace(a.Key) && !string.IsNullOrWhiteSpace(a.Label), $"ambience ref non-empty: {a.Key}");
    Expect(a.AssetGuid > 0L && ambienceGuids.Add(a.AssetGuid), $"ambience ref GUID positive & unique: {a.AssetGuid}");
}

// 6. Spawn tag parsing & event matching
var parsedTags = WorldEventsPolicy.ParseSpawnTags(" winter , Halloween;WINTER  double_xp\n ");
Expect(parsedTags.Length == 3 && parsedTags[0] == "winter" && parsedTags[1] == "Halloween" && parsedTags[2] == "double_xp", "ParseSpawnTags trims, splits, deduplicates case-insensitively");
Expect(WorldEventsPolicy.MatchesSpawnTagOrEventKey("HALLOWEEN", "winter,Halloween"), "MatchesSpawnTagOrEventKey matches case-insensitively");
Expect(!WorldEventsPolicy.MatchesSpawnTagOrEventKey("summer", "winter,Halloween"), "MatchesSpawnTagOrEventKey rejects unmatched key");
Expect(!WorldEventsPolicy.MatchesSpawnTagOrEventKey("", "winter"), "MatchesSpawnTagOrEventKey rejects empty candidate");
Expect(!WorldEventsPolicy.MatchesSpawnTagOrEventKey("winter", ""), "MatchesSpawnTagOrEventKey rejects empty tag config");

// 7. Hotkey chord detector edge detection & focus gating
var chord = new HotkeyChordDetector();
Expect(!chord.Update(windowFocused: false, modifierDown: true, keyDown: true), "unfocused window suppresses Ctrl+F9");
Expect(!chord.Update(windowFocused: true, modifierDown: true, keyDown: false), "modifier alone does not trigger");
Expect(!chord.Update(windowFocused: true, modifierDown: false, keyDown: true), "F9 alone does not trigger");
Expect(chord.Update(windowFocused: true, modifierDown: true, keyDown: true), "focused Ctrl+F9 triggers on rising edge");
Expect(!chord.Update(windowFocused: true, modifierDown: true, keyDown: true), "holding Ctrl+F9 does not retrigger");
Expect(!chord.Update(windowFocused: true, modifierDown: true, keyDown: false), "releasing F9 clears latch");
Expect(chord.Update(windowFocused: true, modifierDown: true, keyDown: true), "pressing F9 again triggers second edge");
Expect(!chord.Update(windowFocused: false, modifierDown: true, keyDown: true), "losing focus resets latch without triggering");
Expect(chord.Update(windowFocused: true, modifierDown: true, keyDown: true), "regaining focus with chord pressed triggers cleanly");

// 8. GameFlagToggleGuard reversible bit semantics & counterexamples
ExpectThrows<ArgumentOutOfRangeException>(() => new GameFlagToggleGuard(0), "GameFlagToggleGuard rejects 0");
ExpectThrows<ArgumentOutOfRangeException>(() => new GameFlagToggleGuard(-1), "GameFlagToggleGuard rejects negative");
ExpectThrows<ArgumentOutOfRangeException>(() => new GameFlagToggleGuard(3), "GameFlagToggleGuard rejects multi-bit mask");

var hitGuard = new GameFlagToggleGuard(WorldEventsPolicy.MoonGameFlagDisableHitReactions);
int baseFlags = 1 | 2048; // unrelated flags preserved
int f1 = hitGuard.Apply(baseFlags, wantOverrideEnabled: false, desiredState: true);
Expect(f1 == baseFlags && hitGuard.HasCaptured && !hitGuard.OriginalEnabled && !hitGuard.OverrideActive, "guard captures original=false without mutating");
int f2 = hitGuard.Apply(f1, wantOverrideEnabled: true, desiredState: true);
Expect(f2 == (baseFlags | 128) && hitGuard.OverrideActive, "guard sets DisableHitReactions bit preserving other flags");
int f3 = hitGuard.Apply(f2, wantOverrideEnabled: false, desiredState: true);
Expect(f3 == baseFlags && !hitGuard.OverrideActive, "guard restores exact original=false bit on disable");

hitGuard.ResetSession();
int preSetFlags = baseFlags | 128;
int p1 = hitGuard.Apply(preSetFlags, wantOverrideEnabled: true, desiredState: false);
Expect(p1 == baseFlags && hitGuard.OriginalEnabled, "guard can clear a pre-set bit while remembering original=true");
int p2 = hitGuard.Apply(p1, wantOverrideEnabled: false, desiredState: false);
Expect(p2 == preSetFlags, "guard restores original=true bit when override ends");

// 9. BuildGuard negative tests (temp fake tree, no real game files touched!)
string tempRoot = Path.Combine(Path.GetTempPath(), "nrfw_t060_guard_test_" + Guid.NewGuid().ToString("N"));
try
{
    string fakeSteamApps = Path.Combine(tempRoot, "steamapps");
    string fakeGame = Path.Combine(fakeSteamApps, "common", "FakeGame");
    string fakeMods = Path.Combine(fakeGame, "Mods");
    string fakeMetaDir = Path.Combine(fakeGame, "NoRestForTheWicked_Data", "il2cpp_data", "Metadata");
    Directory.CreateDirectory(fakeMods);
    Directory.CreateDirectory(fakeMetaDir);

    ExpectThrows<InvalidOperationException>(() => WorldEventsBuildGuard.Verify(fakeMods, null), "BuildGuard rejects missing appmanifest");

    File.WriteAllText(Path.Combine(fakeSteamApps, "appmanifest_1371980.acf"), "\"AppState\" { \"buildid\" \"99999999\" }");
    ExpectThrows<InvalidOperationException>(() => WorldEventsBuildGuard.Verify(fakeMods, null), "BuildGuard rejects mismatched buildid");

    File.WriteAllText(Path.Combine(fakeSteamApps, "appmanifest_1371980.acf"), "\"AppState\" { \"buildid\" \"22928553\" }");
    File.WriteAllBytes(Path.Combine(fakeGame, "GameAssembly.dll"), new byte[16]);
    ExpectThrows<InvalidOperationException>(() => WorldEventsBuildGuard.Verify(fakeMods, null), "BuildGuard rejects mismatched GameAssembly.dll size");
}
finally
{
    try { Directory.Delete(tempRoot, true); } catch { }
}

// 10. Hook registry non-empty & unique
Expect(WorldEventsPolicy.Hooks.Length == 11, "hook registry declares 11 audited hooks");
Expect(WorldEventsPolicy.Hooks.Any(h => h.Callback == "BeforeGameDestroy" && h.IsPrefix), "end cleanup precedes native teardown");
var draft = new WorldEventsConfig { EventSpawnTags = " ONE,two", XpMultiplier = 3 };
var frozen = new DirectorSettings(draft);
draft.XpMultiplier = 1; frozen.Edit().EventSpawnTags = "three";
Expect(frozen.XpMultiplier == 3 && frozen.Matches(" one ") && !frozen.Matches("three"), "published config and parsed tags isolate editors");
var issued = new DirectorSession(1,true,17);
Expect(issued.Accepts(issued), "matching live authority accepts");
Expect(!issued.Accepts(new(2,true,17)) && !issued.Accepts(new(1,true,18)) && !issued.Accepts(new(1,true,17)), "epoch, role, and revoked lease cannot replay");
Expect(frozen.NeedsCalendar(true) && !frozen.NeedsCalendar(false) && !new DirectorSettings(new()).NeedsCalendar(true), "calendar requires offline and non-vanilla settings");
Expect(frozen.ReleaseView(1,issued,1) && !frozen.ReleaseView(1,issued,0) && frozen.ReleaseView(0,issued,0), "restore targets bound manager epoch only; replaced epochs retire");
Expect(!new DirectorSettings(new(){WeatherOverrideEnabled=true}).ReleaseView(1,issued,1), "later weather lock supersedes old restore");
Expect(!chord.StandaloneEdge(false,true,true) && !chord.StandaloneEdge(true,true,true) && !chord.StandaloneEdge(true,true,false) && chord.StandaloneEdge(true,true,true), "standalone ignores held F9 after focus/dock transition until released");
var unknown = new DirectorSession(1,false,17); var noHero = new DirectorSession(1,true,0);
Expect(!unknown.Accepts(unknown) && !noHero.Accepts(noHero), "unknown mode or absent hero cannot issue");
var failures = new HookFailures(); var fault = new Exception("native unavailable");
Expect(failures.Fail("clock", fault).Contains(fault.ToString()), "first error includes exception");
for (int i=0; i<4; i++) { failures.Success(); failures.Fail("clock", fault); }
Expect(!failures.Disabled, "nonconsecutive failures do not trip");
for (int i=0; i<3; i++) failures.Fail("clock",fault);
Expect(failures.Fail("clock",fault).Contains("DISABLED clock suppressed=8") && failures.Disabled && failures.Fail("clock",fault)==null, "breaker emits one summary then stays silent");
Expect(WorldEventsPolicy.Hooks.All(h => !string.IsNullOrWhiteSpace(h.Assembly) && !string.IsNullOrWhiteSpace(h.Type) && !string.IsNullOrWhiteSpace(h.Method) && !string.IsNullOrWhiteSpace(h.Callback)), "all hook specs have non-empty metadata");

Console.WriteLine($"WorldEventsTests: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
