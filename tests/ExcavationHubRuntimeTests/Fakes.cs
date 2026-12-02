using System.Reflection;
namespace HarmonyLib
{
    public class HarmonyMethod { public int priority; public HarmonyMethod(MethodInfo m) { } }
    public class Priority { public const int First = 1; }
    public class Harmony { public Harmony(string s) { } public void Patch(MethodInfo m, HarmonyMethod prefix=null, HarmonyMethod postfix=null) { } public void UnpatchSelf() { } }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays { public class Il2CppReferenceArray<T> { public int Length => 0; public T this[int i] => default; } }
namespace UnityEngine
{
    public struct Vector2 { }
    public record struct Color(float r,float g,float b,float a) { public static Color white => new(1,1,1,1); }
    public class GUILayoutOption { public IntPtr Pointer; }
    public class GUIContent { public string text; }
    public class GUIStyle { public IntPtr Pointer; public static GUIStyle none => null; }
    public partial class GUILayoutUtility { } public partial class GUI { } public partial class GUILayout { }
}
