using System;
using System.Collections.Generic;

// Every dependency that would attach hooks or touch Unity/IL2CPP is replaced at
// the entry point's boundary. These fixtures record calls; they never load game
// DLLs, create files, attach detours or interpret real player configuration.
namespace MelonLoader
{
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonInfoAttribute : Attribute
    {
        public string Name { get; }
        public string Version { get; }
        public MelonInfoAttribute(Type type, string name, string version, string author, string url)
        { Name = name; Version = version; }
    }
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonGameAttribute : Attribute
    { public MelonGameAttribute(string author, string game) { } }
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class MelonAdditionalDependenciesAttribute : Attribute
    { public MelonAdditionalDependenciesAttribute(string name) { } }
    public class MelonMod
    {
        public MelonInfoAttribute Info { get; } = (MelonInfoAttribute)Attribute.GetCustomAttribute(
            typeof(MelonMod).Assembly, typeof(MelonInfoAttribute));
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
    internal static class Boundary
    {
        public static readonly List<string> Calls = new List<string>();
        public static bool RejectBuild, RejectRuntime, RejectHud, RejectFourth, RejectKeepers, RejectExpansion;
        public static int ConfiguredWeaponClass;
        public static CrucibleExpansionConfig ConfiguredExpansion;
        public static BruiserBodyConfig ConfiguredBruiserBody;
        public static DeadTideBruiserBodyConfig ConfiguredDeadTideBruiserBody;
        public static DualGroupChallengeConfig ConfiguredDualGroupChallenge;
        public static void Reset()
        { FourthKeepersRuntime.StopWithoutNativeReads(); Calls.Clear(); RejectBuild = false; RejectRuntime = false; RejectHud = false; RejectFourth = false; RejectKeepers = false; RejectExpansion = false; ConfiguredWeaponClass = -1; ConfiguredExpansion = null; ConfiguredBruiserBody = null; ConfiguredDeadTideBruiserBody = null; ConfiguredDualGroupChallenge = null; }
        public static void Install(string name) { Calls.Add(name); }
    }
    internal static class BuildGuard
    {
        public static void Verify(string path, Action<string> log)
        {
            Boundary.Calls.Add("verify-build");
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
        public static void Install(Action<string> info, Action<string> error) { Boundary.Install("phase2-repair"); }
        public static void Tick() { Boundary.Calls.Add("phase2-tick"); }
        public static void StopWithoutUnityReads() { Boundary.Calls.Add("phase2-stop"); }
    }
    internal static class BossRushProgressionRepair { public static void Install() { Boundary.Install("progression-repair"); } }
    internal static class BossTraceDropRepair { public static void Install() { Boundary.Install("trace-drop"); } }
    internal static class BrokenVowBossRepair { public static void Install() { Boundary.Install("broken-vow"); } }
    internal static class BrokenVowGroundMark
    {
        public static void Install() { Boundary.Install("broken-vow-ground"); }
        public static void Tick() { Boundary.Calls.Add("ground-tick"); }
    }
    internal static class BossTracePickupDiagnostics { public static void Install() { Boundary.Install("trace-pickup"); } }
    internal static class HuskBossNameRepair { public static void Install() { Boundary.Install("husk-name"); } }
    internal static class EchoCapRepair { public static void Install() { Boundary.Install("echo-cap"); } }
    internal static class RitualAnimatorRepair { public static void Install() { Boundary.Install("ritual-animator"); } }
    internal static class RitualViewRepair
    {
        public static void PrepareHelpers(Action<string> log) { Boundary.Install("ritual-preflight"); }
        public static void Install(Action<string> log) { Boundary.Install("ritual-view"); }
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
    internal static class EnemyRestorationBruiserBodyRepair
    {
        public static void Configure(BruiserBodyConfig config) { Boundary.ConfiguredBruiserBody = config; }
    }
    internal static class EnemyRestorationDeadTideBruiserRepair
    {
        public static void Configure(DeadTideBruiserBodyConfig config) { Boundary.ConfiguredDeadTideBruiserBody = config; }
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
        public static object ResolveReadyPlaylist(object frame) => null;
        public static void Install() { Boundary.Install("fourth-runtime"); }
        public static void Fail(string stage) { Boundary.Install("fourth-fail"); }
        public static void StopWithoutNativeReads() { Boundary.Install("fourth-runtime-stop"); }
    }
    internal static class FourthKeepersRuntime
    {
        public static bool Installed { get; private set; }
        public static void Install() { Boundary.Install("keepers"); Installed = true; }
        public static void StopWithoutNativeReads() { Boundary.Install("keepers-stop"); Installed = false; }
    }
    internal static class KeepersBossConfigRepair
    {
        public static void InstallSimulationAndHud()
        {
            Boundary.Install("keepers-hud");
            if (Boundary.RejectKeepers) throw new InvalidOperationException("fixture keepers install failure");
        }
        public static void InstallStandbyViewHooks() => Boundary.Install("keepers-standby");
        public static void StopStandbyViewHooksWithoutUnityReads() => Boundary.Install("standby-stop");
    }
    internal static class CrucibleExpansionRuntime
    {
        public static object ResolveReadyFifthPlaylist(object frame) => null;
        public static void Configure(CrucibleExpansionConfig config) { Boundary.ConfiguredExpansion = config; }
        public static void Install()
        {
            Boundary.Install("expansion-runtime");
            if (Boundary.RejectExpansion) throw new InvalidOperationException("fixture expansion installation failed");
        }
        public static void Fail(string stage) { Boundary.Install("expansion-fail"); }
        public static void StopWithoutNativeReads() { Boundary.Install("expansion-runtime-stop"); }
    }
    internal static class DualGroupChallengeRuntime
    {
        public static void Install(DualGroupChallengeConfig config)
        {
            Boundary.ConfiguredDualGroupChallenge = config;
            if (config != null && config.Enabled) Boundary.Install("dual-challenge-install");
        }
        public static void TickMainThread()
        {
            if (Boundary.ConfiguredDualGroupChallenge != null && Boundary.ConfiguredDualGroupChallenge.Enabled)
                Boundary.Install("dual-challenge-tick");
        }
        public static void StopWithoutNativeReads()
        {
            if (Boundary.ConfiguredDualGroupChallenge != null && Boundary.ConfiguredDualGroupChallenge.Enabled)
                Boundary.Install("dual-challenge-stop");
        }
    }
    internal static class FifthTrialEntry
    {
        public static void Install(Func<object, object> resolve, Action<string> log, Action<string> error)
        { Boundary.Install("fifth-entry"); }
        public static void Flush() { Boundary.Install("fifth-flush"); }
        public static void StopWithoutUnityReads() { Boundary.Install("fifth-entry-stop"); }
    }
    internal static class BowgunInputRepair
    {
        public static void Configure(int value) { Boundary.ConfiguredWeaponClass = value; }
        public static void Install() { Boundary.Install("bowgun-input"); }
        public static void UpdateLocalHero() { Boundary.Calls.Add("bowgun-update"); }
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
