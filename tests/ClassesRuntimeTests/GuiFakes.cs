namespace UnityEngine;
public class Object { public HideFlags hideFlags; public static void Destroy(Object o) {} }
public enum HideFlags { DontSave }
public enum CursorLockMode { None, Locked }
public static class Cursor { public static bool visible; public static CursorLockMode lockState = CursorLockMode.Locked; }
public record struct Color(float R,float G,float B,float A) { public static Color white => default; }
public struct Vector2 {}
public record struct Rect(float X,float Y,float W,float H);
public class Texture2D : Object { public Texture2D(int w,int h) {} public void SetPixel(int x,int y,Color c) {} public void Apply() {} }
public class RectOffset { public int left,right,top,bottom; }
public class State { public Texture2D background; public Color textColor; }
public class GUIStyle { public GUIStyle(GUIStyle s) {} public RectOffset padding = new(); public State normal = new(), hover = new(), active = new(); public int fontSize; public bool richText; }
public class GUISkin { public GUIStyle box = new(null), label = new(null), button = new(null); }
public static class Screen { public static int width=1200,height=800; }
public static class GUI
{
    public static GUISkin skin = new(); public static bool ThrowBox; public static string Click;
    public static bool Hit(string text) { if (Click == null || !text.Contains(Click)) return false; Click=null; return true; }
    public static void Box(Rect r,string text,GUIStyle style) { if(ThrowBox) throw new InvalidOperationException("injected draw"); }
    public static void Label(Rect r,string text,GUIStyle style) {} public static bool Button(Rect r,string text,GUIStyle style) => Hit(text);
    public static Vector2 BeginScrollView(Rect r,Vector2 v,Rect size) => v; public static void EndScrollView() {}
}
public static class GUILayout
{
    public static object Width(float w) => null; public static object Height(float h) => null;
    public static void Label(string text,GUIStyle style=null) {} public static bool Button(string text, GUIStyle style, object option) => GUI.Hit(text);
    public static void BeginHorizontal() {} public static void EndHorizontal() {} public static void Space(float h) {}
    public static void BeginVertical(params object[] o) {} public static void EndVertical() {} public static Vector2 BeginScrollView(Vector2 v,object o) => v; public static void EndScrollView() {}
}
