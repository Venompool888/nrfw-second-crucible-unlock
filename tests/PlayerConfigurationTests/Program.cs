using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;
using MelonLoader;
using Nrfw;

internal static class Program
{
    private static int _failures;
    private static int _tests;
    private static readonly string[] ExpectedInstall =
    {
        "verify-build", "music-guard", "runtime-unlock", "phase2-repair",
        "progression-repair", "trace-drop", "broken-vow", "trace-pickup",
        "husk-name", "echo-cap", "bowgun-input", "third-entry", "ritual-preflight",
        "hud-preflight", "voice-preflight", "enemy-restoration", "third-runtime", "third-hud", "third-spawning", "fourth-entry", "fourth-runtime", "fourth-keepers", "keepers-boss-sim", "ritual-animator", "ritual-view", "keepers-boss-view", "broken-vow-ground",
        "floor-shuffler-heal", "offering-gate",
    };

    private static int Main()
    {
        Run("no configuration activates all accepted repairs with 300 traces", () =>
        {
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            AssertRuntime(mod, 300);
            var normalText = mod.LoggerInstance.Messages.Single(m => m.StartsWith("[version-label] enabled text="));
            mod.OnUpdate();
            Equal((normalText["[version-label] enabled text=".Length..], false), mod.BadgeValue);
        });
        Run("version label, boss trace quantity, and online_hot_slim are exposed to player preferences", () =>
        {
            var mod = Initialize();
            Equal("show_version_label,boss_trace_drop_amount,online_hot_slim", string.Join(",", MelonPreferences.Registered));
            var labelLog = mod.LoggerInstance.Messages.Single(message => message.StartsWith("[version-label]"));
            Assert(labelLog.StartsWith("[version-label] enabled text=NRFW "),
                "initialization should report the label enabled, not shown");
            mod.OnLateInitializeMelon();
            Assert(Boundary.OnlineHotSlim, "online_hot_slim should default to true");
            Assert(!string.IsNullOrEmpty(Boundary.OnlineGateSignature), "online gate signature missing");
        });
        Run("online_hot_slim can be disabled via preferences and badge reflects slimmed mods", () =>
        {
            MelonPreferences.Existing["online_hot_slim"] = false;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(!Boundary.OnlineHotSlim, "online_hot_slim=false did not propagate");
            Boundary.SlimmedNames = new[] { "死灵法术", "幽灵术" };
            Boundary.SlimStateVersion = 1;
            mod.OnUpdate();
            Assert(mod.BadgeValue.Item1.Contains("联机瘦身(已禁用: 幽灵术, 死灵法术)", StringComparison.Ordinal),
                "badge did not show slimmed mods: " + mod.BadgeValue.Item1);
            mod.OnApplicationQuit();
            Equal(1, Boundary.OnlineGateShutdowns);
        });
        Run("version label can be disabled", () =>
        {
            MelonPreferences.Existing["show_version_label"] = false;
            var mod = Initialize();
            mod.OnUpdate();
            Equal(0, mod.BadgeCreates);
            Equal("[version-label] disabled", mod.LoggerInstance.Messages.Single(message => message.StartsWith("[version-label]")));
        });
        Run("badge is created once and only changed content or tint is applied", () =>
        {
            var mod = Initialize();
            mod.OnUpdate();
            mod.OnUpdate();
            var shown = "[version-label] shown text=" + mod.BadgeValue.Item1;
            Equal(1, mod.BadgeUpdates);
            mod.SetBadgeValue("new version", false);
            mod.OnUpdate();
            Equal(("new version", false), mod.BadgeValue);
            mod.SetBadgeValue("new version", true);
            mod.OnUpdate();
            Equal(("new version", true), mod.BadgeValue);
            Equal(3, mod.BadgeUpdates);
            Equal(1, mod.BadgeCreates);
            Equal(shown, mod.LoggerInstance.Messages.Single(m => m.StartsWith("[version-label] shown")));
        });
        Run("failed badge reports the step once and never retries", () =>
        {
            var mod = Initialize();
            mod.RejectBadgeFont = true;
            mod.OnUpdate();
            mod.OnUpdate();
            Equal(1, mod.BadgeCreates);
            Equal(1, mod.BadgeDestroys);
            Equal(0, mod.BadgeUpdates);
            Assert(!mod.LoggerInstance.Messages.Any(m => m.StartsWith("[version-label] shown")), "reported shown after failure");
            Equal("[version-label] failed step=font: NotSupportedException: fixture font unavailable", mod.LoggerInstance.Warnings.Single());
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
        Run("supported build and file sizes pass", () =>
        {
            var result = BuildGuard.Evaluate("\"buildid\"\t\"22928553\"", () => 217805824, () => 31206504);
            Equal(new BuildGuardResult(BuildGuardStatus.Ok, "22928553"), result);
        });
        foreach (var test in new[]
        {
            (Manifest: "\"buildid\" \"22928554\"", AssemblySize: (long?)null, MetadataSize: (long?)null,
                Status: BuildGuardStatus.WrongBuild, Found: "22928554", File: (string)null,
                Zh: "检测到 Build 22928554", En: "detected Build 22928554"),
            (Manifest: "\"buildid\" \"unknown\"", AssemblySize: (long?)null, MetadataSize: (long?)null,
                Status: BuildGuardStatus.WrongBuild, Found: (string)null, File: (string)null,
                Zh: "未能读取 Build 号", En: "could not read the Build ID"),
            (Manifest: (string)null, AssemblySize: (long?)null, MetadataSize: (long?)null,
                Status: BuildGuardStatus.ManifestMissing, Found: (string)null, File: (string)null,
                Zh: "找不到 appmanifest_1371980.acf", En: "appmanifest_1371980.acf is missing"),
            (Manifest: "\"buildid\" \"22928553\"", AssemblySize: (long?)217805823, MetadataSize: (long?)null,
                Status: BuildGuardStatus.FileSizeMismatch, Found: "22928553", File: "GameAssembly.dll",
                Zh: "检测到 Build 22928553，但 GameAssembly.dll 大小不符", En: "detected Build 22928553, but GameAssembly.dll has an unexpected size"),
            (Manifest: "\"buildid\" \"22928553\"", AssemblySize: (long?)217805824, MetadataSize: (long?)31206505,
                Status: BuildGuardStatus.FileSizeMismatch, Found: "22928553", File: "global-metadata.dat",
                Zh: "检测到 Build 22928553，但 global-metadata.dat 大小不符", En: "detected Build 22928553, but global-metadata.dat has an unexpected size"),
        })
            Run("unsupported build notice: " + test.Zh, () =>
            {
                var result = BuildGuard.Evaluate(test.Manifest, () => test.AssemblySize.Value, () => test.MetadataSize.Value);
                Equal(new BuildGuardResult(test.Status, test.Found, test.File), result);
                Boundary.UnsupportedBuild = result;
                var mod = Initialize();
                mod.OnUpdate();
                mod.OnLateInitializeMelon();
                var error = mod.LoggerInstance.Errors.Single();
                Equal($"[build-guard] 需要 Steam Build 22928553；{test.Zh}。本 mod 已停用，游戏照常运行。支持的版本见 README。 | " +
                    $"Requires Steam Build 22928553; {test.En}. This mod is disabled; the game will continue to run normally. See README for supported versions.", error);
                Assert(Boundary.Calls.Contains("verify-build") && !Boundary.Calls.Contains("music-guard"), "guard did not block hook installation");
                mod.OnUpdate();
                Equal(($"NRFW 公开版 {NrfwPluginVersion.Value} · 版本不符，已停用", true), mod.BadgeValue);
                Equal(1, mod.BadgeCreates);
                Equal(2, mod.BadgeUpdates);
            });
        Run("unsupported build notice respects disabled badge preference", () =>
        {
            MelonPreferences.Existing["show_version_label"] = false;
            Boundary.UnsupportedBuild = new BuildGuardResult(BuildGuardStatus.ManifestMissing);
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            mod.OnUpdate();
            Equal(0, mod.BadgeCreates);
            Equal(1, mod.LoggerInstance.Errors.Count);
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
            Equal("enemy-pump,third-flush,fourth-flush,bowgun-update", string.Join(",", Boundary.Calls));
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
        Run("quit stops new helpers without native cleanup calls", () =>
        {
            var mod = Initialize();
            mod.OnApplicationQuit();
            Equal("third-hud-stop,third-entry-stop,third-spawning-stop,third-runtime-stop,enemy-stop,fourth-entry-stop,fourth-runtime-stop,floor-shuffler-stop,offering-gate-stop,third-flush,fourth-flush,phase2-stop", string.Join(",", Boundary.Calls));
        });
        Run("T-042 heal installation failure keeps the offering gate and every accepted repair", () =>
        {
            Boundary.RejectHeal = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.Calls.Contains("floor-shuffler-stop") && Boundary.Calls.Contains("offering-gate"), "gate skipped after heal failure");
            Assert(Boundary.Calls.Contains("broken-vow-ground") && Boundary.Calls.Contains("ritual-view"), "accepted repairs skipped");
            Assert(mod.LoggerInstance.Errors.Count == 1 && mod.LoggerInstance.Errors[0].Contains("[floor-shuffler] installation failed"), "heal failure not reported once");
        });
        Run("T-042 gate installation failure is isolated and reported", () =>
        {
            Boundary.RejectGate = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(Boundary.Calls.Contains("floor-shuffler-heal") && Boundary.Calls.Contains("offering-gate-stop"), "gate failure not stopped");
            Assert(mod.LoggerInstance.Errors.Count == 1 && mod.LoggerInstance.Errors[0].Contains("[offer-gate] installation failed"), "gate failure not reported once");
            Assert(mod.LoggerInstance.Messages.Any(m => m.Contains("[runtime-unlock]")), "loader did not finish after gate failure");
        });
        // T-042 review: an upstream view/cosmetic install failure must not silently drop the crash heal or the gate.
        foreach (var upstream in new[]
        {
            (Name: "ritual view", Last: "ritual-view", Set: (Action)(() => Boundary.RejectRitualView = true), Message: "fixture ritual view installation failed"),
            (Name: "ground mark", Last: "broken-vow-ground", Set: (Action)(() => Boundary.RejectGround = true), Message: "fixture ground mark installation failed"),
            (Name: "phase2 repair", Last: "phase2-repair", Set: (Action)(() => Boundary.RejectPhase2 = true), Message: "fixture phase2 installation failed"),
        })
            Run("T-042 heal and gate still install last after an upstream " + upstream.Name + " failure", () =>
            {
                upstream.Set();
                var mod = Initialize();
                mod.OnLateInitializeMelon();
                int failed = Boundary.Calls.IndexOf(upstream.Last);
                Assert(failed >= 0, "upstream fixture not reached");
                Equal(upstream.Last + ",floor-shuffler-heal,offering-gate", string.Join(",", Boundary.Calls.Skip(failed)));
                Assert(!Boundary.Calls.Contains("floor-shuffler-stop") && !Boundary.Calls.Contains("offering-gate-stop"), "T-042 parts stopped");
                Assert(mod.LoggerInstance.Errors.Count == 1 && mod.LoggerInstance.Errors[0].Contains(upstream.Message), "upstream failure not reported once");
            });
        // T-144: each module installs in its own try; one failure is reported once and every other module still installs, in order.
        foreach (var isolated in new[]
        {
            (Name: "broken vow", Set: (Action)(() => Boundary.RejectBrokenVow = true), Tag: "[broken-vow] installation failed", Message: "fixture broken vow installation failed"),
            (Name: "ritual animator", Set: (Action)(() => Boundary.RejectRitualAnimator = true), Tag: "[ritual-animator] installation failed", Message: "fixture ritual animator installation failed"),
        })
            Run("T-144 a failing " + isolated.Name + " install leaves every other module installed in order", () =>
            {
                isolated.Set();
                var mod = Initialize();
                mod.OnLateInitializeMelon();
                Equal(string.Join(",", ExpectedInstall), string.Join(",", Boundary.Calls));
                Assert(mod.LoggerInstance.Errors.Count == 1 && mod.LoggerInstance.Errors[0].StartsWith(isolated.Tag) &&
                    mod.LoggerInstance.Errors[0].Contains(isolated.Message), "module failure not reported once under its own tag");
                Assert(mod.LoggerInstance.Messages.Any(m => m.Contains("[runtime-unlock]")), "loader did not finish after an isolated module failure");
                mod.OnLateUpdate();
                Assert(Boundary.Calls.Contains("phase2-tick") && Boundary.Calls.Contains("ground-tick"), "later repairs not active after an isolated failure");
            });
        Run("T-042 heal and gate are not installed when the runtime unlock fails", () =>
        {
            Boundary.RejectRuntime = true;
            var mod = Initialize();
            mod.OnLateInitializeMelon();
            Assert(!Boundary.Calls.Contains("floor-shuffler-heal") && !Boundary.Calls.Contains("offering-gate"), "T-042 installed without the runtime unlock");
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
