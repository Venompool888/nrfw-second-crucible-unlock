using System.Reflection;
namespace UnityEngine
{
    public class GameObject
    {
        public bool activeSelf; public object[] Children = Array.Empty<object>();
        public void SetActive(bool value) => activeSelf = value;
        public T[] GetComponentsInChildren<T>(bool all) => Children.OfType<T>().ToArray();
    }
    public class GUILayoutOption { }
    public static class GUILayout { public static void Label(string s, GUILayoutOption[] options) { } public static void Space(float f) { } }
}
namespace HarmonyLib
{
    public class HarmonyMethod { public HarmonyMethod(MethodInfo m) { if (m == null) throw new ArgumentNullException(); } }
    public class Harmony
    {
        public static int Hooks; int owned;
        public Harmony(string id) { }
        public void Patch(MethodInfo method, HarmonyMethod prefix, HarmonyMethod postfix) { ++Hooks; ++owned; }
        public void UnpatchSelf() { Hooks -= owned; owned = 0; }
    }
}
namespace MelonLoader.Utils
{
    public static class MelonEnvironment
    {
        public static string UserDataDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "fake-host-" + Guid.NewGuid().ToString("N"));
        public static string ModsDirectory => UserDataDirectory;
    }
}
namespace MelonLoader
{
    public class MelonInfoAttribute : Attribute { public MelonInfoAttribute(Type t, string name, string version, string author) { } }
    public class MelonGameAttribute : Attribute { public MelonGameAttribute(string dev, string name) { } }
    public class MelonAdditionalDependenciesAttribute : Attribute { public MelonAdditionalDependenciesAttribute(string dep) { } }
    public class Logger { public List<string> Warnings = new(); public void Warning(string s) => Warnings.Add(s); public void Error(string s) => throw new Exception(s); public void Msg(string s) { } }
    public class MelonMod
    {
        public Logger LoggerInstance = new(); public HarmonyLib.Harmony HarmonyInstance = new("fake"); public void Unregister(string msg, bool silent) { }
        public virtual void OnApplicationQuit() { } public virtual void OnInitializeMelon() { } public virtual void OnDeinitializeMelon() { } public virtual void OnUpdate() { }
    }
    public class MelonPreferences { public static Category CreateCategory(string key, string title) => new(); }
    public class Category { public Entry CreateEntry(string key, bool value, string description) => new() { Value = value }; }
    public class Entry { public bool Value; }
}
namespace Nrfw { internal static class ExcavationModeGate { internal static bool Check(Action<string> warn) => true; } }
namespace WorldExtras { internal static class WorldExtrasBuildGuard { internal static void Verify(string path, Action<string> log) { } } }
