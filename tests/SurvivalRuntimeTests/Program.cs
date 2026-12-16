using Il2Cppframeworks.session;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Survival;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Survival;

return SurvivalMod.Run();

namespace Survival
{
    public sealed partial class SurvivalMod : FakeMod
    {
        private static readonly List<string> Logs = new();
        private static void Write(string s) => Logs.Add(s);
        private static void FlushLogs() { }
        private static void Unpatch() { }
        private static void Assert(bool b, string reason) { if (!b) throw new Exception(reason); }
        private static Frame Start(SurvivalMod mod, bool online = false, string realm = "A")
        {
            RuntimeConfig config = new();
            var session = new Session { IsOnline = online };
            AfterCreateRuntimeConfig(session, new RealmContents { RealmName = realm }, ref config);
            Il2CppReferenceArray<SystemBase> systems = new(0);
            AfterCreateSystems(config, null, ref systems);
            bool expected = !online && realm == "A";
            Assert(config.User.SurvivalEnabled == expected && systems.Length == (expected ? 2 : 0), "prepared systems/config");
            var frame = new Frame { RuntimeConfig = config, Current = session.Game };
            ViewFrame.Active = new ViewFrame { Frame = frame };
            mod.OnLateUpdate();
            return frame;
        }
        private static bool Active() { bool result = false; AfterIsSurvivalModeActiveNoArg(ref result); return result; }
        private static SurvivalModeConfig Config(SurvivalModeConfig original) { AfterGetSurvivalConfig(ref original); return original; }
        private static void Death(Frame f, ulong hero = 42) => AfterSurvivalPlayerDied(f, new EntityRef { Raw = hero }, default, default, 0);

        internal static int Run()
        {
            int count = 0;
            void Scenario(string name, Action run) { run(); Console.WriteLine("PASS " + name); count++; }
            var mod = new SurvivalMod();
            _installed = true;
            _settings = new SurvivalSettings { Enabled = true, SurvivalRealmName = "A", EnablePermadeath = true, MaxRespawnAttempts = 7 };
            var original = SurvivalModeConfig.Instance;
            var fields = original.GetType().GetFields().Where(x => x.Name.StartsWith("m_")).ToArray();
            Assert(fields.Length == 30, "baseline field fixture");
            var baseline = fields.Select(x => x.GetValue(original)).ToArray();
            Scenario("A -> menu -> normal B: all 30 baseline fields, private-copy ownership and unload", () =>
            {
                var f = Start(mod); AfterEndOfFrame(f); mod.OnUpdate();
                var clone = Config(original);
                Assert(Active() && clone != original && clone.m_enablePermadeath && clone.m_maxRespawnAttempts == 7, "active copy");
                var other = new SurvivalModeConfig(); Assert(Config(other) == other, "foreign replacement not overwritten");
                ViewFrame.Active = null; mod.OnLateUpdate(); mod.OnUpdate();
                Assert(!Active() && Config(original) == original && clone.Destroyed && !original.Destroyed, "menu releases override");
                Assert(Logs.Any(x => x.Contains("session END") && x.Contains("reason=view-ended")), "session end reported");
                Start(mod, realm: "B"); Assert(!Active() && Config(original) == original, "normal offline B not activated");
                Start(mod, online: true); Assert(!Active() && Config(original) == original, "online session not activated");
                Assert(baseline.SequenceEqual(fields.Select(x => x.GetValue(original))), "original changed");
            });
            Scenario("1800 actual EOF + death callbacks: getter storm, switch, recycled hero and one-shot setup", () =>
            {
                Frame f = Start(mod);
                var old = f; int errors = Logs.Count; int previousInit = SurvivalModeAPI.Calls;
                for (int i = 0; i < 1800; i++)
                {
                    if (i == 900)
                    {
                        Assert(Disabled("end-of-frame") && f.VerifiedReads < 12, "getter storm bounded");
                        Assert(_sessionDeathCount == 1 && !Disabled("death"), "EOF failure isolated");
                        f = Start(mod);
                        Assert(_sessionDeathCount == 0 && !Disabled("end-of-frame") && _hungerCompIndex == -1, "fresh generation");
                        bool foreign = false; AfterIsSurvivalModeActiveFrame(old, ref foreign); Assert(!foreign, "foreign frame");
                    }
                    if (i == 1350)
                    {
                        f = Start(mod);
                        Assert(_sessionDeathCount == 0 && _boundHeroRaw == 42 && !_initializedInFrame, "switch during 1800-frame run starts a fresh generation");
                    }
                    f.Number = i;
                    f.ThrowVerified = i < 900;
                    AfterEndOfFrame(f);
                    f.ThrowVerified = false;
                    if (i == 8 || i == 908 || i == 1358) { Death(f); Death(f); Death(f, 77); }
                }
                Assert(_initializedInFrame && SurvivalModeAPI.Calls == previousInit + 2 && _sessionDeathCount == 1, "once per generation/hero");
                var lines = Logs.Skip(errors).ToList();
                Assert(lines.Count(x => x.Contains("ERROR [end-of-frame]")) == 2 && lines.Any(x => x.Contains("Frame.get_IsVerified")) && lines.Any(x => x.Contains("suppressed=2 DISABLED")), "stack + bounded summary");
                var oldGen = _generation; f = Start(mod);
                Assert(oldGen != _generation && Logs.Any(x => x.Contains("reason=create-config")), "generation reset ends previous session");
                AfterEndOfFrame(f);
                Il2CppReferenceArray<SystemBase> systems = new(0); AfterCreateSystems(f.RuntimeConfig, null, ref systems);
                Assert(!Active() && systems.Length == 0 && _boundHeroRaw == 0 && _sessionDeathCount == 0, "no replay without fresh candidate");
            });
            Scenario("explicit destroy revokes accessor before next UI tick; foreign destroy is ignored", () =>
            {
                Start(mod); var owner = _running; AfterSessionDestroy(new Session()); Assert(Active(), "foreign destroy");
                AfterSessionDestroy(owner); Assert(!Active() && Config(original) == original, "immediate release");
                Start(mod); AfterSessionDestroy(owner); Assert(Active(), "late destruction from last session");
                ViewFrame.Active.IsDisposed = true; mod.OnLateUpdate(); Assert(!Active() && Config(original) == original, "disposed view");
            });
            Scenario("death getter breaker does not block EOF; transient faults do not fuse", () =>
            {
                var f = Start(mod);
                for (int i = 0; i < 1800; i++)
                {
                    f.Number = i; f.ThrowVerified = true; Death(f); f.ThrowVerified = false;
                    AfterEndOfFrame(f);
                }
                Assert(Disabled("death") && !Disabled("end-of-frame") && _initializedInFrame && _hudSnapshot.HasDangerInfo, "death-only breaker");
            });
            Scenario("EOF recheck: predicted frame, rebind, throwing and null Game", () =>
            {
                var f = Start(mod);
                int before = SurvivalModeAPI.Calls;
                f.Verified = false; AfterEndOfFrame(f); f.Verified = true;
                Assert(!_initializedInFrame && SurvivalModeAPI.Calls == before, "predicted frame does not initialize");
                ViewFrame.Active.Local.Raw = 77; mod.OnLateUpdate(); Assert(_boundHeroRaw == 77 && !_hudSnapshot.HasBoundHero, "rebind clears snapshot");
                AfterEndOfFrame(f); Assert(_initializedInFrame && SurvivalModeAPI.Calls == before + 1, "verified frame initializes once");
                f.ThrowGame = true; AfterEndOfFrame(f); f.ThrowGame = false;
                Assert(Active(), "single faulted Game read is isolated");
                f.Current = null; AfterEndOfFrame(f); Assert(!Active(), "null Game ends session");
                ViewFrame.Active.Local.Raw = 42;
            });
            Scenario("Players getter and no bound hero: never count foreign death", () =>
            {
                var f = Start(mod); ViewFrame.Active.ThrowPlayers = true;
                for (int i = 0; i < 600; i++) { mod.OnLateUpdate(); Death(f); }
                Assert(_boundHeroRaw == 0 && _sessionDeathCount == 0, "stale binding");
                Assert(Active(), "binding failure must not disable native survival");
            });
            Scenario("non-idempotent initializer failure: never replay partial native call", () =>
            {
                var f = Start(mod); int before = SurvivalModeAPI.Calls; SurvivalModeAPI.Throw = true;
                for (int i = 0; i < 600; i++) { f.Number = i; AfterEndOfFrame(f); }
                Assert(!_initializedInFrame && Disabled("initialize") && SurvivalModeAPI.Calls == before + 1 && _hudSnapshot.HasDangerInfo, "partial init isolated");
                SurvivalModeAPI.Throw = false; mod.OnDeinitializeMelon(); Assert(Config(original) == original && !Active(), "unload cleanup");
            });
            Console.WriteLine($"SurvivalRuntimeTests: {count}/{count} scenarios PASS"); return 0;
        }
    }
}
