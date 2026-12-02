using ThirdPerson;

int checks = 0;
int failures = 0;

void Check(bool condition, string label)
{
    checks++;
    if (!condition)
    {
        failures++;
        Console.WriteLine("FAIL: " + label);
    }
}

bool Approx(float actual, float expected, float eps = 1e-4f) =>
    MathF.Abs(actual - expected) <= eps;

// 1. Virtual key parsing (positive + negative cases)
Check(ThirdPersonPolicy.TryParseVirtualKey("F7", out int vkF7, out string nameF7) && vkF7 == 0x76 && nameF7 == "F7", "parse F7");
Check(ThirdPersonPolicy.TryParseVirtualKey("  f12 ", out int vkF12, out string nameF12) && vkF12 == 0x7B && nameF12 == "F12", "parse lowercase trimmed F12");
Check(ThirdPersonPolicy.TryParseVirtualKey("v", out int vkV, out string nameV) && vkV == 'V' && nameV == "V", "parse single letter key");
Check(ThirdPersonPolicy.TryParseVirtualKey("0", out int vk0, out string name0) && vk0 == '0' && name0 == "0", "parse digit key");
Check(ThirdPersonPolicy.TryParseVirtualKey("Oem3", out int vkTilde, out string nameTilde) && vkTilde == 0xC0 && nameTilde == "Backquote", "parse Oem3 alias");
Check(ThirdPersonPolicy.TryParseVirtualKey("0x77", out int vkHex, out string nameHex) && vkHex == 0x77 && nameHex == "0x77", "parse hex virtual key");
Check(!ThirdPersonPolicy.TryParseVirtualKey("", out _, out _), "reject empty key");
Check(!ThirdPersonPolicy.TryParseVirtualKey("   ", out _, out _), "reject whitespace key");
Check(!ThirdPersonPolicy.TryParseVirtualKey("F13", out _, out _), "reject unsupported F13");
Check(!ThirdPersonPolicy.TryParseVirtualKey("NotAKey", out _, out _), "reject unknown key name");
Check(!ThirdPersonPolicy.TryParseVirtualKey("0x01", out _, out _), "reject left mouse button VK");
Check(!ThirdPersonPolicy.TryParseVirtualKey("0x02", out _, out _), "reject right mouse button VK");
Check(!ThirdPersonPolicy.TryParseVirtualKey("0xFF", out _, out _), "reject out-of-range hex VK");

// 2. Settings normalization & clamping (valid, bounds, NaN/Infinity negative cases)
var defaults = ThirdPersonPolicy.NormalizeSettings(
    true, "F7", 4.2f, 1.65f, 1.45f, 0.55f, 65f, 2.0f, true, true, true);
Check(defaults.Enabled && defaults.ToggleVirtualKey == 0x76 && !defaults.ToggleKeyUsedFallback, "valid defaults pass unchanged");
Check(defaults.SanitizedFieldCount == 0, "valid defaults report zero sanitized fields");

var clampedLow = ThirdPersonPolicy.NormalizeSettings(
    true, "InvalidKey", -5f, 0.01f, -1f, -99f, 5f, -3f, false, false, false);
Check(clampedLow.ToggleKeyUsedFallback && clampedLow.ToggleVirtualKey == 0x76 && clampedLow.ToggleKeyName == "F7", "invalid key falls back to F7");
Check(Approx(clampedLow.Distance, ThirdPersonPolicy.MinDistanceLimit), "distance clamps to min");
Check(Approx(clampedLow.HeightOffset, ThirdPersonPolicy.MinHeightOffsetLimit), "height offset clamps to min");
Check(Approx(clampedLow.LookAtHeight, ThirdPersonPolicy.MinLookAtHeightLimit), "look-at height clamps to min");
Check(Approx(clampedLow.RightShoulderOffset, ThirdPersonPolicy.MinShoulderOffsetLimit), "shoulder offset clamps to min");
Check(Approx(clampedLow.Fov, ThirdPersonPolicy.MinFovLimit), "fov clamps to min");
Check(Approx(clampedLow.MouseSensitivity, ThirdPersonPolicy.MinMouseSensitivityLimit), "mouse sensitivity clamps to min");
Check(clampedLow.SanitizedFieldCount == 7, "all 7 invalid/low fields counted");

var clampedHigh = ThirdPersonPolicy.NormalizeSettings(
    true, "F8", 99f, 99f, 99f, 99f, 999f, 999f, true, true, true);
Check(clampedHigh.ToggleVirtualKey == 0x77 && !clampedHigh.ToggleKeyUsedFallback, "F8 accepted");
Check(Approx(clampedHigh.Distance, ThirdPersonPolicy.MaxDistanceLimit), "distance clamps to max");
Check(Approx(clampedHigh.HeightOffset, ThirdPersonPolicy.MaxHeightOffsetLimit), "height clamps to max");
Check(Approx(clampedHigh.LookAtHeight, ThirdPersonPolicy.MaxLookAtHeightLimit), "look-at clamps to max");
Check(Approx(clampedHigh.RightShoulderOffset, ThirdPersonPolicy.MaxShoulderOffsetLimit), "shoulder clamps to max");
Check(Approx(clampedHigh.Fov, ThirdPersonPolicy.MaxFovLimit), "fov clamps to max");
Check(Approx(clampedHigh.MouseSensitivity, ThirdPersonPolicy.MaxMouseSensitivityLimit), "mouse sensitivity clamps to max");
Check(clampedHigh.SanitizedFieldCount == 6, "all 6 high fields counted");

var nonFinite = ThirdPersonPolicy.NormalizeSettings(
    true, "F7", float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.NaN, float.PositiveInfinity, float.NaN, true, true, true);
Check(Approx(nonFinite.Distance, ThirdPersonPolicy.DefaultDistance), "NaN distance falls back to default");
Check(Approx(nonFinite.HeightOffset, ThirdPersonPolicy.DefaultHeightOffset), "+Inf height falls back to default");
Check(Approx(nonFinite.LookAtHeight, ThirdPersonPolicy.DefaultLookAtHeight), "-Inf lookAt falls back to default");
Check(Approx(nonFinite.RightShoulderOffset, ThirdPersonPolicy.DefaultRightShoulderOffset), "NaN shoulder falls back to default");
Check(Approx(nonFinite.Fov, ThirdPersonPolicy.DefaultFov), "+Inf fov falls back to default");
Check(Approx(nonFinite.MouseSensitivity, ThirdPersonPolicy.DefaultMouseSensitivity), "NaN sensitivity falls back to default");
Check(nonFinite.SanitizedFieldCount == 6, "all 6 non-finite fields sanitized");

// 3. Derived config profile invariants
var profile = ThirdPersonPolicy.BuildConfigProfile(defaults);
Check(profile.MinDistance > 0f && profile.MinDistance < profile.DefaultDistance && profile.DefaultDistance < profile.MaxDistance, "distance range ordered");
Check(profile.MinPitch < 0f && profile.MaxPitch > 0f && profile.MinPitch < profile.MaxPitch, "pitch limits ordered");
Check(profile.MouseSensitivityX > 0f && profile.MouseSensitivityY > 0f, "mouse sensitivity positive");
Check(profile.CollisionRadius > 0f && profile.CollisionSmoothTime > 0f, "collision parameters positive");
Check(profile.HardLockMaxDistance >= profile.SoftLockMaxDistance && profile.SoftLockMaxDistance > 0f, "lock-on distances ordered");
Check(Approx(profile.LockOnOffsetX, defaults.RightShoulderOffset), "lock-on X mirrors shoulder offset");
Check(Approx(ThirdPersonPolicy.FallbackPositive(0f, 5f), 5f), "FallbackPositive replaces zero");
Check(Approx(ThirdPersonPolicy.FallbackPositive(-2f, 5f), 5f), "FallbackPositive replaces negative");
Check(Approx(ThirdPersonPolicy.FallbackPositive(float.NaN, 5f), 5f), "FallbackPositive replaces NaN");
Check(Approx(ThirdPersonPolicy.FallbackPositive(3.5f, 5f), 3.5f), "FallbackPositive preserves valid positive value");

// 4. Key edge detector state machine
var edge = new KeyEdgeDetector(cooldownMs: 250);
Check(!edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 1000), "initial held key at startup must not trigger");
Check(!edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 1100), "continuous hold does not trigger");
Check(!edge.Update(isKeyDown: false, isApplicationFocused: true, nowMs: 1200), "key release does not trigger");
Check(edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 1300), "clean rising edge triggers once");
Check(!edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 1350), "holding after trigger does not double-fire");
Check(!edge.Update(isKeyDown: false, isApplicationFocused: true, nowMs: 1400), "release does not fire");
Check(!edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 1500), "re-press inside 250ms cooldown is debounced");
Check(!edge.Update(isKeyDown: false, isApplicationFocused: true, nowMs: 1520), "release after debounced press");
Check(edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 1600), "press after cooldown expires triggers");
Check(!edge.Update(isKeyDown: false, isApplicationFocused: false, nowMs: 2000), "unfocused release ignored");
Check(!edge.Update(isKeyDown: true, isApplicationFocused: false, nowMs: 2100), "key pressed while unfocused must not trigger");
Check(!edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 2200), "refocusing with key still held must not misfire");
Check(!edge.Update(isKeyDown: false, isApplicationFocused: true, nowMs: 2300), "release after refocus");
Check(edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 2400), "fresh press after refocus triggers");
edge.Reset();
Check(!edge.Update(isKeyDown: true, isApplicationFocused: true, nowMs: 3000), "Reset restores initial held-key guard");

// 5. Camera mode state machine (transitions + every safety block)
var gameplayCtx = new ToggleSafetyContext(
    pluginEnabled: true,
    hasCamera: true,
    isLocalCamera: true,
    cameraActiveAndEnabled: true,
    hasTarget: true,
    isMenuOpen: false,
    isOverlayBlocking: false,
    isInCinematic: false,
    cinematicWeight: 0f,
    currentMode: CameraModeKind.Gameplay);

var enterDecision = CameraModeStateMachine.EvaluateToggle(gameplayCtx);
Check(enterDecision.Allowed && enterDecision.TargetMode == CameraModeKind.ThirdPerson && enterDecision.Reason == "enter-third-person", "Gameplay toggles to ThirdPerson");

var tpCtx = new ToggleSafetyContext(true, true, true, true, true, false, false, false, 0f, CameraModeKind.ThirdPerson);
var exitDecision = CameraModeStateMachine.EvaluateToggle(tpCtx);
Check(exitDecision.Allowed && exitDecision.TargetMode == CameraModeKind.Gameplay && exitDecision.Reason == "exit-third-person", "ThirdPerson toggles back to Gameplay");

var defaultCtx = new ToggleSafetyContext(true, true, true, true, true, false, false, false, 0f, CameraModeKind.Default);
var defaultDecision = CameraModeStateMachine.EvaluateToggle(defaultCtx);
Check(defaultDecision.Allowed && defaultDecision.TargetMode == CameraModeKind.ThirdPerson, "Default mode toggles to ThirdPerson");

// Negative/safety failure cases for toggle
Check(!CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(false, true, true, true, true, false, false, false, 0f, CameraModeKind.Gameplay)).Allowed, "blocked when plugin disabled");
Check(!CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, false, true, true, true, false, false, false, 0f, CameraModeKind.Gameplay)).Allowed, "blocked when camera missing");
Check(!CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, false, true, true, false, false, false, 0f, CameraModeKind.Gameplay)).Allowed, "blocked for non-local camera");
Check(!CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, true, false, true, false, false, false, 0f, CameraModeKind.Gameplay)).Allowed, "blocked when camera inactive");
Check(!CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, true, true, false, false, false, false, 0f, CameraModeKind.Gameplay)).Allowed, "blocked when hero target missing");
var menuDecision = CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, true, true, true, true, false, false, 0f, CameraModeKind.Gameplay));
Check(!menuDecision.Allowed && menuDecision.Reason == "menu-open", "blocked while menu is open");
var overlayDecision = CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, true, true, true, false, true, false, 0f, CameraModeKind.Gameplay));
Check(!overlayDecision.Allowed && overlayDecision.Reason == "overlay-blocking", "blocked while overlay blocks input");
var cineFlagDecision = CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, true, true, true, false, false, true, 0f, CameraModeKind.Gameplay));
Check(!cineFlagDecision.Allowed && cineFlagDecision.Reason == "in-cutscene", "blocked during cutscene flag");
var cineWeightDecision = CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, true, true, true, false, false, false, 0.25f, CameraModeKind.Gameplay));
Check(!cineWeightDecision.Allowed && cineWeightDecision.Reason == "in-cutscene", "blocked during active cinematic camera weight");
var debugDecision = CameraModeStateMachine.EvaluateToggle(new ToggleSafetyContext(true, true, true, true, true, false, false, false, 0f, CameraModeKind.Debug));
Check(!debugDecision.Allowed && debugDecision.Reason == "in-debug-camera", "blocked when Debug free-camera is active");

// Safe auto-exit checks
Check(!CameraModeStateMachine.ShouldForceSafeExit(tpCtx, out _), "healthy ThirdPerson stays active");
Check(!CameraModeStateMachine.ShouldForceSafeExit(gameplayCtx, out _), "Gameplay never requests auto-exit");
Check(CameraModeStateMachine.ShouldForceSafeExit(new ToggleSafetyContext(false, true, true, true, true, false, false, false, 0f, CameraModeKind.ThirdPerson), out string r1) && r1 == "plugin-disabled", "auto-exit when plugin disabled");
Check(CameraModeStateMachine.ShouldForceSafeExit(new ToggleSafetyContext(true, false, true, true, true, false, false, false, 0f, CameraModeKind.ThirdPerson), out string r2) && r2 == "camera-lost", "auto-exit when camera lost");
Check(CameraModeStateMachine.ShouldForceSafeExit(new ToggleSafetyContext(true, true, true, true, false, false, false, false, 0f, CameraModeKind.ThirdPerson), out string r3) && r3 == "hero-target-lost", "auto-exit when target lost");

// 6. Horizontal right-shoulder offset math
var shiftRight = ThirdPersonPolicy.ApplyHorizontalShoulderOffset(10f, 2f, 5f, 0f, 0f, 1f, 0.55f);
Check(shiftRight.Applied && Approx(shiftRight.X, 10.55f) && Approx(shiftRight.Y, 2f) && Approx(shiftRight.Z, 5f), "looking +Z shifts +X for right shoulder");

var shiftLeft = ThirdPersonPolicy.ApplyHorizontalShoulderOffset(10f, 2f, 5f, 0f, 0f, 1f, -0.55f);
Check(shiftLeft.Applied && Approx(shiftLeft.X, 9.45f) && Approx(shiftLeft.Y, 2f) && Approx(shiftLeft.Z, 5f), "negative shoulder offset shifts left");

var shiftEast = ThirdPersonPolicy.ApplyHorizontalShoulderOffset(0f, 1f, 0f, 1f, -0.3f, 0f, 1.0f);
Check(shiftEast.Applied && Approx(shiftEast.X, 0f) && Approx(shiftEast.Y, 1f) && Approx(shiftEast.Z, -1.0f), "looking +X shifts -Z (Unity left-handed right)");

var shiftVertical = ThirdPersonPolicy.ApplyHorizontalShoulderOffset(1f, 2f, 3f, 0f, 1f, 0f, 0.55f);
Check(!shiftVertical.Applied && Approx(shiftVertical.X, 1f) && Approx(shiftVertical.Z, 3f), "purely vertical look vector safely no-ops");

var shiftZero = ThirdPersonPolicy.ApplyHorizontalShoulderOffset(1f, 2f, 3f, 0f, 0f, 1f, 0f);
Check(!shiftZero.Applied, "zero shoulder offset no-ops");

var shiftNan = ThirdPersonPolicy.ApplyHorizontalShoulderOffset(1f, 2f, 3f, float.NaN, 0f, 1f, 0.55f);
Check(!shiftNan.Applied, "NaN look direction safely no-ops");

// 7. BuildGuard policy (public 22928553 only, no hashing)
string validManifest = "\"AppState\"\n{\n\t\"appid\"\t\t\"1371980\"\n\t\"buildid\"\t\t\"22928553\"\n}";
Check(BuildGuardPolicy.ParseSteamBuildId(validManifest) == "22928553", "parse Steam buildid 22928553");
Check(BuildGuardPolicy.ParseSteamBuildId("") == "", "empty manifest yields empty buildid");
Check(BuildGuardPolicy.Validate("22928553", ThirdPersonPolicy.ExpectedGameAssemblySize, ThirdPersonPolicy.ExpectedMetadataSize, out _), "matching build 22928553 validates");
Check(!BuildGuardPolicy.Validate("99999999", ThirdPersonPolicy.ExpectedGameAssemblySize, ThirdPersonPolicy.ExpectedMetadataSize, out _), "wrong buildid fails closed");
Check(!BuildGuardPolicy.Validate("22928553", 12345, ThirdPersonPolicy.ExpectedMetadataSize, out _), "wrong GameAssembly size fails closed");
Check(!BuildGuardPolicy.Validate("22928553", ThirdPersonPolicy.ExpectedGameAssemblySize, 12345, out _), "wrong metadata size fails closed");

// 8. Hook plan integrity & bare hotkey modifier guard
Check(ThirdPersonPolicy.Version == "0.1.0-combo.20261203-1", "T-100 version");
Check(ThirdPersonHookPlan.Hooks.Length == 9, "9 Harmony hooks declared");
Check(CameraModeStateMachine.ShouldForceSafeExit(new ToggleSafetyContext(true, false, false, false, false, false, false, false, 0, CameraModeKind.Default), out _), "lost camera clears tracking even when mode unreadable");
Check(ThirdPersonHookPlan.Dependencies.Length == 59, "all runtime API dependencies declared for PE audit");
Check(ThirdPersonHookPlan.Hooks.Select(h => h.Type + "." + h.Method).Distinct().Count() == ThirdPersonHookPlan.Hooks.Length, "all hook targets are distinct");
Check(ThirdPersonPolicy.IsBareHotkeyPressed(true, false, false, false), "bare F7 allowed");
Check(!ThirdPersonPolicy.IsBareHotkeyPressed(true, true, false, false), "Ctrl+F7 blocked (no Allies conflict)");
Check(!ThirdPersonPolicy.IsBareHotkeyPressed(true, false, true, false), "Alt+F7 blocked");
Check(!ThirdPersonPolicy.IsBareHotkeyPressed(true, false, false, true), "Shift+F7 blocked");
Check(!ThirdPersonPolicy.IsBareHotkeyPressed(false, false, false, false), "unpressed F7 false");

Check(RequestPolicy.CanApprove(1,1,7,7,true,true), "verified offline owner accepted");
Check(!RequestPolicy.CanApprove(1,2,7,7,true,true), "raw reused across sessions rejected");
Check(!RequestPolicy.CanApprove(1,1,7,8,true,true), "different hero rejected");
Check(!RequestPolicy.CanApprove(1,1,0,0,true,true), "unbound hero rejected");
Check(!RequestPolicy.CanApprove(1,1,7,7,false,true), "predicted frame rejected");
Check(!RequestPolicy.CanApprove(1,1,7,7,true,false), "not positively offline rejected");
Check(!RequestPolicy.CanApprove(0,0,7,7,true,true), "before session start rejected");
Check(ThirdPersonPolicy.KeyConflicts(0x76,"0x76",0x71), "hex alias conflicts with Hub");
Check(ThirdPersonPolicy.KeyConflicts(0x71,null,0x71), "missing Hub preference reserves default");
Check(!ThirdPersonPolicy.KeyConflicts(0x76,"F2",0x71), "default bare F7 has no conflict");
var budget = new FailureBudget(); var ex = new Exception("sample");
Check(budget.Fail("site",ex,0).Contains("sample"), "first error detail");
for (int i=1;i<=6;i++) Check(budget.Fail("site",ex,i)==null, "burst suppressed " + i);
budget.Success();
Check(budget.Fail("site",ex,10000)?.Contains("suppressed=7")==true && !budget.Disabled,"successful recovery breaks streak but preserves suppression count");
for (int i=1;i<=6;i++) budget.Fail("site",ex,10000+i);
Check(budget.Fail("site",ex,10007)?.Contains("DISABLED site; consecutive=8; suppressed=7")==true && budget.Disabled, "consecutive failures isolate site");
Check(budget.Fail("site",ex,30000)==null, "no repeat DISABLED");
Console.WriteLine($"{checks} checks; {failures} failures");
Environment.ExitCode = failures == 0 ? 0 : 1;
