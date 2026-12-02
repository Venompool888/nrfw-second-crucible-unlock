using Il2Cppframeworks.session;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Survival;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Survival;
using Canvas = Nrfw.Ui.UguiCanvasRoot;

return SurvivalMod.Run();

namespace Survival
{
    public sealed partial class SurvivalMod : FakeMod
    {
        private static readonly List<string> Logs = new();
        private static void Write(string s) => Logs.Add(s);
        private static void FlushLogs() { }
        private static void Unpatch() { }
        private static bool PollHudHotkey() => false;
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
            Scenario("A -> menu -> normal B: all 30 baseline fields, overlay ownership and unload", () =>
            {
                var f = Start(mod); AfterEndOfFrame(f); mod.OnUpdate();
                var clone = Config(original);
                Assert(Active() && Canvas.Visible && clone != original && clone.m_enablePermadeath && clone.m_maxRespawnAttempts == 7, "active copy");
                var other = new SurvivalModeConfig(); Assert(Config(other) == other, "foreign replacement not overwritten");
                Assert(ToggleHudVisible(), "A issues request");
                ViewFrame.Active = null; mod.OnLateUpdate(); mod.OnUpdate();
                Assert(!Active() && !Canvas.Visible && Config(original) == original && clone.Destroyed && !original.Destroyed, "menu releases override");
                Assert(Logs.Any(x => x.Contains("HUD DROP reason=view-ended")), "stale request reported");
                Start(mod, realm: "B"); Assert(!Active() && Config(original) == original && !ToggleHudVisible(), "normal offline B not activated");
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
                        Assert(ToggleHudVisible(), "UI request issued just before switch");
                        f = Start(mod);
                        Assert(Requests.IsEmpty && _hudVisible && _sessionDeathCount == 0, "old request dropped during 1800-frame run");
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
                Assert(ToggleHudVisible(), "queued before reset"); var oldGen = _generation; f = Start(mod);
                Assert(oldGen != _generation && Logs.Any(x => x.Contains("HUD DROP reason=create-config")), "generation reset drops issued work");
                AfterEndOfFrame(f); Assert(_hudVisible, "A request cannot toggle B");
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
            Scenario("request recheck: predicted, rebind, absent entity, valid, unknown and throwing Game", () =>
            {
                var f = Start(mod);
                ToggleHudVisible(); f.Verified = false; AfterEndOfFrame(f); f.Verified = true;
                ToggleHudVisible(); ViewFrame.Active.Local.Raw = 77; mod.OnLateUpdate(); AfterEndOfFrame(f);
                ToggleHudVisible(); f.EntityExists = false; AfterEndOfFrame(f); f.EntityExists = true;
                Assert(_hudVisible, "invalid request changed HUD");
                ToggleHudVisible(); AfterEndOfFrame(f); Assert(!_hudVisible, "valid toggle");
                ToggleHudVisible(); f.ThrowGame = true; AfterEndOfFrame(f); f.ThrowGame = false;
                Assert(!_hudVisible && Requests.IsEmpty, "faulted Game ignored");
                ToggleHudVisible(); f.Current = null; AfterEndOfFrame(f); Assert(!Active() && Requests.IsEmpty, "null Game ends session");
            });
            Scenario("Players getter and no bound hero: never count foreign death", () =>
            {
                var f = Start(mod); ViewFrame.Active.ThrowPlayers = true;
                for (int i = 0; i < 600; i++) { mod.OnLateUpdate(); Death(f); }
                Assert(_boundHeroRaw == 0 && _sessionDeathCount == 0 && !ToggleHudVisible(), "stale binding");
                Assert(Active(), "binding failure must not disable native survival");
            });
            Scenario("HUD intermittent error, consecutive breaker, fresh generation recovers", () =>
            {
                var f = Start(mod); AfterEndOfFrame(f);
                mod.OnUpdate(); int roots = Nrfw.Ui.UguiCanvasHelper.Created;
                for (int i = 0; i < 600; i++) mod.OnUpdate();
                Assert(Nrfw.Ui.UguiCanvasHelper.Created == roots, "stable HUD reused its non-interactive canvas");
                for (int i = 0; i < 6; i++) { Canvas.Throw = i % 2 == 0; mod.OnUpdate(); }
                Assert(Canvas.Visible && !Disabled("hud"), "intermittent HUD faults");
                Canvas.Throw = true;
                for (int i = 0; i < 600; i++) mod.OnUpdate();
                Assert(!Canvas.Visible && Disabled("hud") && Active(), "HUD-only breaker");
                Canvas.Throw = false; f = Start(mod); AfterEndOfFrame(f); mod.OnUpdate(); Assert(Canvas.Visible, "HUD recovered");
            });
            Scenario("non-idempotent initializer failure: never replay partial native call", () =>
            {
                var f = Start(mod); int before = SurvivalModeAPI.Calls; SurvivalModeAPI.Throw = true;
                for (int i = 0; i < 600; i++) { f.Number = i; AfterEndOfFrame(f); }
                Assert(!_initializedInFrame && Disabled("initialize") && SurvivalModeAPI.Calls == before + 1 && _hudSnapshot.HasDangerInfo, "partial init isolated");
                SurvivalModeAPI.Throw = false; mod.OnDeinitializeMelon(); Assert(Config(original) == original && !Active() && !Canvas.Visible, "unload cleanup");
            });
            Console.WriteLine($"SurvivalRuntimeTests: {count}/{count} scenarios PASS"); return 0;
        }
    }
}
