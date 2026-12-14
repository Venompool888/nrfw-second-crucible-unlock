using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;
using MelonLoader;

internal static class Program
{
    private static int _failures;
    private static int _tests;
    private static readonly string[] ExpectedInstall =
    {
        "verify-build", "music-guard", "runtime-unlock", "phase2-repair",
        "progression-repair", "trace-drop", "broken-vow", "trace-pickup",
        "husk-name", "echo-cap", "bowgun-input", "third-entry", "ritual-preflight",
        "hud-preflight", "voice-preflight", "enemy-restoration", "third-runtime", "third-hud", "third-spawning", "fourth-entry", "fourth-runtime", "keepers", "keepers-hud", "expansion-runtime", "fifth-entry", "ritual-animator", "ritual-view", "keepers-standby", "broken-vow-ground",
    };

    private static int Main()
    {
        Run("startup identifies the plugin, version, build line and source revision", () =>
        {
            var mod = Initialize();
            string banner = mod.LoggerInstance.Messages.Single(message => message.StartsWith("[nrfw-build] "));
            Assert(banner.StartsWith($"[nrfw-build] plugin=Crucible Unlock version={mod.Info.Version} line=") &&
                banner.Contains(" branch=") && banner.Contains(" commit="), "incomplete build banner");
        });
        Run("no configuration activates all accepted repairs with 300 traces", () =>
        {
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            AssertRuntime(mod, 300);
        });
        Run("player preferences expose boss trace quantity and T-050 expansion toggles", () =>
        {
            Initialize();
            Equal("boss_trace_drop_amount,enable_arena_f1,enable_hidden_boons,enable_skip_floor_boons,enable_fifth_trial,enable_fourth_keepers,enable_keepers_coordinator,enable_bounty_elites_expansion,restore_inquisitor_bruiser_body,restore_dead_tide_bruiser_body,enable_dual_group_challenge,dual_group_challenge_hotkeys",
                string.Join(",", MelonPreferences.Registered));
        });
        foreach (string mode in new[] { "probe", "runtime-unlock", "unknown", "unlock", "unlock-dry", "" })
            Run("legacy mode '" + mode + "' and disabled repairs cannot block release", () =>
            {
                SeedLegacy(mode);
                var original = new Dictionary<string, object>(MelonPreferences.Existing);
                var mod = Initialize();
                mod.OnLateInitializeMelon();
                AssertRuntime(mod, 300);
                Assert(original.All(pair => Equals(MelonPreferences.Existing[pair.Key], pair.Value)), "legacy values were modified");
            });
        foreach (var test in new[]
        {
            (Input: 77, Expected: 77), (Input: 0, Expected: 0), (Input: 1000, Expected: 1000),
            (Input: -1, Expected: 300), (Input: 1001, Expected: 300),
            (Input: int.MinValue, Expected: 300), (Input: int.MaxValue, Expected: 300),
        })
            Run("trace amount " + test.Input + " resolves to " + test.Expected, () =>
            {
                SeedLegacy("runtime-unlock");
                MelonPreferences.Existing["boss_trace_drop_amount"] = test.Input;
                // A bad setting must reset a previously configured value, not retain it.
                BossTraceDropApi.SetAmount(12);
                var mod = Initialize();
                mod.OnLateInitializeMelon();
                AssertRuntime(mod, test.Expected);
                Equal(test.Input, MelonPreferences.Existing["boss_trace_drop_amount"]);
                Equal(test.Input < 0 || test.Input > 1000 ? 1 : 0, mod.LoggerInstance.Warnings.Count);
            });
        Run("build guard rejection installs no hooks even with legacy probe config", () =>
        {
            SeedLegacy("probe");
            Boundary.RejectBuild = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Equal("verify-build", string.Join(",", Boundary.Calls));
            Assert(mod.LoggerInstance.Errors.Any(message => message.Contains("fixture build mismatch")), "build failure not reported");
            mod.OnLateUpdate();
            Assert(!Boundary.Calls.Contains("phase2-tick"), "phase2 repair activated after guard rejection");
        });
        Run("runtime installation failure rolls back music guard and skips later repairs", () =>
        {
            SeedLegacy("probe");
            Boundary.RejectRuntime = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Equal("verify-build,music-guard,runtime-unlock,music-rollback", string.Join(",", Boundary.Calls));
            Assert(mod.LoggerInstance.Errors.Any(message => message.Contains("fixture runtime installation failed")), "install failure not reported");
        });
        Run("HUD installation failure seals third route while existing repairs still install", () =>
        {
            Boundary.RejectHud = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.Calls.Contains("third-fail"), "third failure not sealed");
            Assert(Boundary.Calls.Contains("third-hud-stop") && Boundary.Calls.Contains("enemy-stop"), "restoration not stopped");
            Assert(!Boundary.Calls.Contains("third-spawning"), "spawner installed after HUD failure");
            Assert(Boundary.Calls.Contains("ritual-view") && Boundary.Calls.Contains("ritual-animator"), "accepted ritual repairs skipped");
            Assert(mod.LoggerInstance.Errors.Any(message => message.Contains("fixture HUD installation failed")), "HUD install failure not reported");
        });
        Run("loader pumps current restoration views before ordinary update", () =>
        {
            var mod = Initialize();
            mod.OnUpdate();
            Equal("enemy-pump,third-flush,fourth-flush,fifth-flush,bowgun-update", string.Join(",", Boundary.Calls));
        });
        Run("fourth installation failure seals fourth route while existing repairs still install", () =>
        {
            Boundary.RejectFourth = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.Calls.Contains("fourth-fail"), "fourth failure not sealed");
            Assert(Boundary.Calls.Contains("fourth-entry-stop"), "fourth entry not stopped");
            Assert(!Boundary.Calls.Contains("fourth-runtime"), "fourth runtime installed after entry failure");
            Assert(Boundary.Calls.Contains("ritual-view") && Boundary.Calls.Contains("ritual-animator"), "accepted ritual repairs skipped");
            Assert(mod.LoggerInstance.Errors.Any(message => message.Contains("fixture fourth installation failed")), "fourth install failure not reported");
        });
        Run("expansion installation failure seals expansion while existing trials still install", () =>
        {
            Boundary.RejectExpansion = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.Calls.Contains("expansion-fail"), "expansion failure not sealed");
            Assert(Boundary.Calls.Contains("fifth-entry-stop"), "fifth entry not stopped");
            Assert(!Boundary.Calls.Contains("fifth-entry"), "fifth entry installed after expansion runtime failure");
            Assert(Boundary.Calls.Contains("fourth-runtime") && Boundary.Calls.Contains("ritual-view"), "existing trials skipped");
            Assert(mod.LoggerInstance.Errors.Any(message => message.Contains("fixture expansion installation failed")), "expansion install failure not reported");
        });
        Run("disabling fourth keepers preserves classic route and independent diagnostics", () =>
        {
            MelonPreferences.Existing["enable_fourth_keepers"] = false;
            MelonPreferences.Existing["enable_keepers_coordinator"] = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.Calls.Contains("fourth-runtime") && Boundary.ConfiguredExpansion.EnableKeepersCoordinator, "classic route or diagnostics lost");
            Assert(!Boundary.Calls.Any(call => call.StartsWith("keepers")), "disabled keepers hooks installed");
        });
        Run("optional HUD failure stops replacement hooks without sealing fourth or fifth", () =>
        {
            Boundary.RejectKeepers = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(!FourthKeepersRuntime.Installed && !Boundary.Calls.Contains("keepers-standby"), "standby installed after failure");
            Assert(!Boundary.Calls.Contains("fourth-fail") && Boundary.Calls.Contains("fifth-entry"), "other routes changed");
        });
        Run("disabling enable_fifth_trial skips fifth entry installation", () =>
        {
            MelonPreferences.Existing["enable_fifth_trial"] = false;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.Calls.Contains("expansion-runtime"), "expansion runtime missing");
            Assert(!Boundary.Calls.Contains("fifth-entry"), "fifth entry installed while disabled");
            Assert(Boundary.ConfiguredExpansion != null && !Boundary.ConfiguredExpansion.EnableFifthTrial, "config flag not propagated");
        });
        Run("disabling restore_inquisitor_bruiser_body propagates false to EnemyRestorationBruiserBodyRepair", () =>
        {
            MelonPreferences.Existing["restore_inquisitor_bruiser_body"] = false;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.ConfiguredBruiserBody != null && !Boundary.ConfiguredBruiserBody.RestoreInquisitorBruiserBody,
                "bruiser body disable flag not propagated");
        });
        Run("disabling restore_dead_tide_bruiser_body propagates false to EnemyRestorationDeadTideBruiserRepair", () =>
        {
            MelonPreferences.Existing["restore_dead_tide_bruiser_body"] = false;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.ConfiguredDeadTideBruiserBody != null && !Boundary.ConfiguredDeadTideBruiserBody.RestoreDeadTideBruiserBody,
                "dead tide bruiser body disable flag not propagated");
        });
        Run("quit stops new helpers without native cleanup calls", () =>
        {
            var mod = Initialize();
            mod.OnApplicationQuit();
            Equal("third-hud-stop,third-entry-stop,third-spawning-stop,third-runtime-stop,enemy-stop,fourth-entry-stop,fourth-runtime-stop,keepers-stop,fifth-entry-stop,expansion-runtime-stop,third-flush,fourth-flush,fifth-flush,phase2-stop", string.Join(",", Boundary.Calls));
        });
        Run("dual group challenge defaults off and forwards true when enabled", () =>
        {
            var defaultMod = Initialize();
            defaultMod.OnLateInitializeMelon();
            Assert(Boundary.ConfiguredDualGroupChallenge != null && !Boundary.ConfiguredDualGroupChallenge.Enabled, "dual group challenge must default off");
            Assert(!Boundary.Calls.Contains("dual-challenge-install"), "disabled dual group challenge must not install hooks");

            Boundary.Reset();
            MelonPreferences.Existing.Clear();
            MelonPreferences.Registered.Clear();
            MelonPreferences.Existing["enable_dual_group_challenge"] = true;
            var enabledMod = Initialize();
            enabledMod.OnLateInitializeMelon();
            Assert(Boundary.ConfiguredDualGroupChallenge != null && Boundary.ConfiguredDualGroupChallenge.Enabled, "enabled flag not forwarded");
            Assert(Boundary.Calls.Contains("dual-challenge-install"), "enabled dual group challenge did not install");
            enabledMod.OnUpdate();
            Assert(Boundary.Calls.Contains("dual-challenge-tick"), "enabled dual group challenge did not tick");
            enabledMod.OnApplicationQuit();
            Assert(Boundary.Calls.Contains("dual-challenge-stop"), "enabled dual group challenge did not stop");
        });
        Console.WriteLine("Player configuration tests: " + (_tests - _failures) + "/" + _tests + " passed (managed entry point only; no game DLL execution)");
        return _failures == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        _tests++;
        Boundary.Reset();
        MelonPreferences.Existing.Clear();
        MelonPreferences.Registered.Clear();
        BossTraceDropApi.ResetToDefault();
        try { test(); Console.WriteLine("PASS " + name); }
        catch (Exception error) { _failures++; Console.WriteLine("FAIL " + name + ": " + error.Message); }
    }
    private static ModMain Initialize()
    {
        var mod = new ModMain();
        mod.OnInitializeMelon();
        return mod;
    }
    private static void SeedLegacy(string mode)
    {
        MelonPreferences.Existing["mode"] = mode;
        foreach (string flag in new[] { "guard_broken_warrick_music", "repair_warrick_phase2_target", "repair_bossrush_progression", "repair_ritual_animator" })
            MelonPreferences.Existing[flag] = false;
        MelonPreferences.Existing["trace_boss_motion"] = true;
        MelonPreferences.Existing["motion_trace_directory"] = "invalid legacy directory";
        MelonPreferences.Existing["bowgun_weapon_class"] = -123;
        MelonPreferences.Existing["AnotherMod.setting"] = "keep me";
    }
    private static void AssertRuntime(ModMain mod, int traces)
    {
        Equal(string.Join(",", ExpectedInstall), string.Join(",", Boundary.Calls));
        Equal(30, Boundary.ConfiguredWeaponClass);
        Equal(traces, BossTraceDropApi.Amount);
        Equal(0, mod.LoggerInstance.Errors.Count);
        mod.OnLateUpdate();
        Assert(Boundary.Calls.Contains("phase2-tick"), "phase2 repair not active");
        Assert(Boundary.Calls.Contains("ground-tick"), "ground warning not updated on display frame");
        Assert(!Boundary.Calls.Contains("motion-sample"), "detailed motion sampling unexpectedly active");
    }
    private static void Assert(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
    private static void Equal<T>(T expected, T actual)
    { Assert(EqualityComparer<T>.Default.Equals(expected, actual), "expected " + expected + "; actual " + actual); }
}
