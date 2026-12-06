using System;
using System.Collections.Generic;

// Every dependency that would attach hooks or touch Unity/IL2CPP is replaced at
// the entry point's boundary. These fixtures record calls; they never load game
// DLLs, create files, attach detours or interpret real player configuration.
namespace MelonLoader
{
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonInfoAttribute : Attribute
    { public MelonInfoAttribute(Type type, string name, string version, string author, string url) { } }
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonGameAttribute : Attribute
    { public MelonGameAttribute(string author, string game) { } }
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonAdditionalDependenciesAttribute : Attribute
    { public MelonAdditionalDependenciesAttribute(string name) { } }
    public class MelonMod
    {
        public MelonLogger.Instance LoggerInstance { get; } = new MelonLogger.Instance();
        public virtual void OnInitializeMelon() { }
        public virtual void OnLateInitializeMelon() { }
        public virtual void OnUpdate() { }
        public virtual void OnLateUpdate() { }
        public virtual void OnApplicationQuit() { }
    }
    public static class MelonLogger
    {
        public sealed class Instance
        {
            public readonly List<string> Messages = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly List<string> Warnings = new List<string>();
            public void Msg(string message) { Messages.Add(message); }
            public void Error(string message) { Errors.Add(message); }
            public void Warning(string message) { Warnings.Add(message); }
        }
    }
    public sealed class MelonPreferences_Entry<T>
    { public T Value { get; set; } }
    public sealed class MelonPreferences_Category
    {
        public MelonPreferences_Entry<T> CreateEntry<T>(string name, T value, string display, string description)
        {
            MelonPreferences.Registered.Add(name);
            if (MelonPreferences.Existing.TryGetValue(name, out object configured))
                value = (T)configured;
            return new MelonPreferences_Entry<T> { Value = value };
        }
    }
    public static class MelonPreferences
    {
        public static readonly List<string> Registered = new List<string>();
        public static readonly Dictionary<string, object> Existing = new Dictionary<string, object>();
        public static MelonPreferences_Category CreateCategory(string id, string display)
            => new MelonPreferences_Category();
    }
}

namespace CrucibleUnlock
{
    public partial class ModMain
    {
        internal int BadgeCreates, BadgeUpdates, BadgeDestroys;
        internal bool RejectBadgeFont;
        internal (string, bool) BadgeValue;
        internal void SetBadgeValue(string text, bool red) => (_versionLabelText, _versionLabelRed) = (text, red);
        private void CreateVersionLabel(ref string step)
        {
            BadgeCreates++;
            step = "font";
            if (RejectBadgeFont) throw new NotSupportedException("fixture font unavailable");
        }
        private void ApplyVersionLabel(string text, bool red) { BadgeUpdates++; BadgeValue = (text, red); }
        private void DestroyVersionLabel() => BadgeDestroys++;
    }

    internal static class Boundary
    {
        public static readonly List<string> Calls = new List<string>();
        public static BuildGuardResult? UnsupportedBuild;
        public static bool RejectBuild, RejectRuntime, RejectHud, RejectFourth, RejectHeal, RejectGate;
        public static bool RejectRitualView, RejectGround, RejectPhase2, RejectBrokenVow, RejectRitualAnimator;
        public static int ConfiguredWeaponClass;
        public static bool OnlineHotSlim;
        public static string OnlineGateSignature;
        public static int OnlineGateShutdowns;
        public static int SlimStateVersion;
        public static string[] SlimmedNames = Array.Empty<string>();
        public static void Reset()
        {
            UnsupportedBuild = null;
            Calls.Clear(); RejectBuild = false; RejectRuntime = false; RejectHud = false; RejectFourth = false;
            RejectHeal = false; RejectGate = false; RejectRitualView = false; RejectGround = false; RejectPhase2 = false;
            RejectBrokenVow = false; RejectRitualAnimator = false;
            FourthTrialRuntime.KeepersRouteProbe = null;
            ConfiguredWeaponClass = -1;
            OnlineHotSlim = false;
            OnlineGateSignature = null;
            OnlineGateShutdowns = 0;
            SlimStateVersion = 0;
            SlimmedNames = Array.Empty<string>();
        }
        public static void Install(string name) { Calls.Add(name); }
    }
    internal static partial class BuildGuard
    {
        public static void Verify(string path, Action<string> log)
        {
            Boundary.Calls.Add("verify-build");
            if (Boundary.UnsupportedBuild is BuildGuardResult result) throw new UnsupportedBuildException(result);
            if (Boundary.RejectBuild) throw new InvalidOperationException("fixture build mismatch");
        }
    }
    internal static class RuntimeUnlock
    {
        public static void Install(Action<string> info, Action<string> error)
        {
            Boundary.Install("runtime-unlock");
            if (Boundary.RejectRuntime) throw new InvalidOperationException("fixture runtime installation failed");
        }
        public static void Flush() { Boundary.Calls.Add("runtime-flush"); }
    }
    internal static class BrokenWarrickMusicGuard
    {
        public static void Install(Action<string> info, Action<string> error) { Boundary.Install("music-guard"); }
        public static void Dispose() { Boundary.Calls.Add("music-rollback"); }
    }
    internal static class WarrickPhase2TargetRepair
    {
        public static void Install(Action<string> info, Action<string> error)
        {
            Boundary.Install("phase2-repair");
            if (Boundary.RejectPhase2) throw new InvalidOperationException("fixture phase2 installation failed");
        }
        public static void Tick() { Boundary.Calls.Add("phase2-tick"); }
        public static void StopWithoutUnityReads() { Boundary.Calls.Add("phase2-stop"); }
    }
    internal static class BossRushProgressionRepair { public static void Install() { Boundary.Install("progression-repair"); } }
    internal static class BossTraceDropRepair { public static void Install() { Boundary.Install("trace-drop"); } }
    internal static class BrokenVowBossRepair
    {
        public static void Install()
        {
            Boundary.Install("broken-vow");
            if (Boundary.RejectBrokenVow) throw new InvalidOperationException("fixture broken vow installation failed");
        }
    }
    internal static class BrokenVowGroundMark
    {
        public static void Install()
        {
            Boundary.Install("broken-vow-ground");
            if (Boundary.RejectGround) throw new InvalidOperationException("fixture ground mark installation failed");
        }
        public static void Tick() { Boundary.Calls.Add("ground-tick"); }
    }
    internal static class BossTracePickupDiagnostics { public static void Install() { Boundary.Install("trace-pickup"); } }
    internal static class HuskBossNameRepair { public static void Install() { Boundary.Install("husk-name"); } }
    internal static class EchoCapRepair { public static void Install() { Boundary.Install("echo-cap"); } }
    internal static class RitualAnimatorRepair
    {
        public static void Install()
        {
            Boundary.Install("ritual-animator");
            if (Boundary.RejectRitualAnimator) throw new InvalidOperationException("fixture ritual animator installation failed");
        }
    }
    internal static class RitualViewRepair
    {
        public static void PrepareHelpers(Action<string> log) { Boundary.Install("ritual-preflight"); }
        public static void Install(Action<string> log)
        {
            Boundary.Install("ritual-view");
            if (Boundary.RejectRitualView) throw new InvalidOperationException("fixture ritual view installation failed");
        }
    }
    internal static class ThirdTrialEntry
    {
        public static void Install(Func<object, object> resolve, Func<bool> ready, Action<string> log, Action<string> error)
        { Boundary.Install("third-entry"); }
        public static void Flush() { Boundary.Install("third-flush"); }
        public static void StopWithoutUnityReads() { Boundary.Install("third-entry-stop"); }
    }
    internal static class ThirdTrialRuntime
    {
        public static bool Enabled => true;
        public static object ResolveReadyPlaylist(object frame) => null;
        public static void Install() { Boundary.Install("third-runtime"); }
        public static void Fail(string stage) { Boundary.Install("third-fail"); }
        public static void StopWithoutNativeReads() { Boundary.Install("third-runtime-stop"); }
    }
    internal static class ThirdTrialSpawning
    {
        public static void Install(Action<string> log, Action<string> error) { Boundary.Install("third-spawning"); }
        public static void StopWithoutNativeReads() { Boundary.Install("third-spawning-stop"); }
    }
    internal static class ThirdTrialHudRepair
    {
        public static void PrepareHelpers(Action<string> log) { Boundary.Install("hud-preflight"); }
        public static void Install()
        {
            Boundary.Install("third-hud");
            if (Boundary.RejectHud) throw new InvalidOperationException("fixture HUD installation failed");
        }
        public static void StopWithoutUnityReads() { Boundary.Install("third-hud-stop"); }
    }
    internal static class EnemyRestorationVoiceRepair
    {
        public static void PrepareHelpers(Action<string> log) { Boundary.Install("voice-preflight"); }
    }
    internal static class EnemyRestorationRuntime
    {
        public static bool CurrentViewsReady => true;
        public static void Install(string directory, bool attachSimulationHook) { Boundary.Install("enemy-restoration"); }
        public static void PumpCurrentViews() { Boundary.Install("enemy-pump"); }
        public static void StopWithoutUnityReads() { Boundary.Install("enemy-stop"); }
    }
    internal static class FourthTrialEntry
    {
        public static void Install(Func<object, object> resolve, Action<string> log, Action<string> error)
        {
            Boundary.Install("fourth-entry");
            if (Boundary.RejectFourth) throw new InvalidOperationException("fixture fourth installation failed");
        }
        public static void Flush() { Boundary.Install("fourth-flush"); }
        public static void StopWithoutUnityReads() { Boundary.Install("fourth-entry-stop"); }
    }
    internal static class FourthTrialRuntime
    {
        public static Func<object, bool> KeepersRouteProbe;
        public static object ResolveReadyPlaylist(object frame) => null;
        public static void Install() { Boundary.Install("fourth-runtime"); }
        public static void Fail(string stage) { Boundary.Install("fourth-fail"); }
        public static void StopWithoutNativeReads() { Boundary.Install("fourth-runtime-stop"); }
    }
    internal static class FourthKeepersRuntime
    {
        public static void Install() { Boundary.Install("fourth-keepers"); }
        public static bool PrepareGame(object frame) => false;
        public static void StopWithoutNativeReads() { Boundary.Install("fourth-keepers-stop"); }
    }
    internal static class KeepersBossConfigRepair
    {
        public static void InstallSimulationAndHud() { Boundary.Install("keepers-boss-sim"); }
        public static void InstallStandbyViewHooks() { Boundary.Install("keepers-boss-view"); }
        public static void StopWithoutNativeReads() { Boundary.Install("keepers-boss-stop"); }
        public static void StopStandbyViewHooksWithoutUnityReads() { Boundary.Install("keepers-boss-view-stop"); }
    }
    internal static class FloorShufflerHeal
    {
        public static void Install()
        {
            Boundary.Install("floor-shuffler-heal");
            if (Boundary.RejectHeal) throw new InvalidOperationException("fixture heal installation failed");
        }
        public static void StopWithoutNativeReads() { Boundary.Install("floor-shuffler-stop"); }
    }
    internal static class OfferingGate
    {
        public static void Install()
        {
            Boundary.Install("offering-gate");
            if (Boundary.RejectGate) throw new InvalidOperationException("fixture gate installation failed");
        }
        public static void StopWithoutNativeReads() { Boundary.Install("offering-gate-stop"); }
    }
    internal static class BowgunInputRepair
    {
        public static void Configure(int value) { Boundary.ConfiguredWeaponClass = value; }
        public static void Install() { Boundary.Install("bowgun-input"); }
        public static void UpdateLocalHero() { Boundary.Calls.Add("bowgun-update"); }
    }
    internal static class CrucibleOnlineGate
    {
        public static void Configure(bool slimmingEnabled, string signature, Action<string> log, Action<string> warn)
        {
            Boundary.OnlineHotSlim = slimmingEnabled;
            Boundary.OnlineGateSignature = signature;
        }
        public static void Shutdown() { Boundary.OnlineGateShutdowns++; }
        public static int GetSlimStateVersion() => Boundary.SlimStateVersion;
        public static string[] GetSlimmedDisplayNames() => Boundary.SlimmedNames;
    }
    internal static class TrialRepairLog { public static void Flush(Action<string> info) { } }
    internal static class BossMotionTrace
    {
        public static void Install(MotionTraceSink sink, Action<string> info, Action<string> error) { Boundary.Install("motion-sampling"); }
        public static void LateUpdate() { Boundary.Calls.Add("motion-sample"); }
        public static void StopSampling() { Boundary.Calls.Add("motion-stop"); }
    }
    internal sealed class MotionTraceRecord { public string note; }
    internal sealed class MotionTraceSink : IDisposable
    {
        public MotionTraceSink(string path) { Boundary.Calls.Add("motion-writer"); }
        public string Error => null;
        public long DroppedCount => 0;
        public long WrittenCount => 0;
        public MotionTraceRecord NewRecord(string kind) => new MotionTraceRecord();
        public bool TryWrite(MotionTraceRecord record) => true;
        public void Dispose() { }
    }
}
