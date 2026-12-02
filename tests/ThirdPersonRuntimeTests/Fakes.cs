using Il2CppQuantum;
using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        public string name;
        public HideFlags hideFlags;
        public bool Destroyed;
        public static Object Instantiate(Object original) => (Object)original.MemberwiseClone();
        public static void Destroy(Object o) => o.Destroyed = true;
        public T Cast<T>() where T : Object => (T)this;
        public static bool operator ==(Object a, Object b) => ReferenceEquals(a,b) ||
            ((a is null || a.Destroyed) && (b is null || b.Destroyed));
        public static bool operator !=(Object a, Object b) => !(a == b);
        public override bool Equals(object o) => ReferenceEquals(this,o);
        public override int GetHashCode() => base.GetHashCode();
    }
    public enum HideFlags { HideAndDontSave = 61 }
    public class ScriptableObject : Object { public static T CreateInstance<T>() where T : new() => new T(); }
    public static class Resources { public static Object[] Templates = {}; public static T[] FindObjectsOfTypeAll<T>() => Templates.OfType<T>().ToArray(); }
    public struct Vector3 { public float x,y,z; public Vector3(float x,float y,float z) => (this.x,this.y,this.z)=(x,y,z); }
    public class Transform : Object { public Vector3 position; }
    public struct LayerMask { public int value; public static int NameToLayer(string _) => 0; }
    public static class Application { public static bool isFocused = true; }
    public static class GUIUtility { public static int keyboardControl; }
    public class GUILayoutOption { }
    public static class GUILayout
    {
        public static GUILayoutOption Width(float _) => null;
        public static void Label(string s, params GUILayoutOption[] o) { }
        public static void Space(float f) { }
        public static void BeginHorizontal(params GUILayoutOption[] o) { }
        public static void EndHorizontal() { }
        public static bool Button(string s, params GUILayoutOption[] o) => false;
        public static bool Toggle(bool b, string s, params GUILayoutOption[] o) => b;
        public static float HorizontalSlider(float v, float min, float max, params GUILayoutOption[] o) => v;
    }
}
namespace Il2CppQuantum
{
    public class SystemSetup { } public class EndOfFrameSystem { } public class SystemBase { }
    public class SimulationConfig { } public class RuntimeConfig { }
    public struct EntityRef { public ulong Raw; }
    public class Game { public bool IsOffline = true; }
    public class Frame
    {
        public bool Verified = true, ThrowVerified, ThrowGame;
        public int Reads;
        public bool IsVerified { get { Reads++; return ThrowVerified ? throw new Exception("verified fault") : Verified; } }
        public Game Current = new();
        public Game Game => ThrowGame ? throw new Exception("game fault") : Current;
        public ulong Hero = 1;
        public bool TryGetPlayerRef(EntityRef e, out int player) { player = 1; return e.Raw == Hero; }
        public EntityRef GetPlayerHero(int p) => new() { Raw = Hero };
    }
}
namespace Il2CppMoon.Forsaken
{
    public enum PlayerCameraMode { Default, Gameplay, Debug=3, ThirdPerson=4 }
    public class PlayerControllerView : UnityEngine.Object { public Menu Menu = new(); public HeroView HeroView = new(); public bool OverlayBlockingInput,m_localPlayerInCinematic; }
    public class HeroView : UnityEngine.Object { public bool IsBoundToEntity=true; public EntityRef EntityRef = new(){Raw=1}; }
    public class Menu : UnityEngine.Object { public bool IsOpen; }
    public class MainMenu { }
    public class ThirdPersonCameraFeatureToggle { }
    public class PlayerCamera : UnityEngine.Object
    {
        public static List<PlayerCamera> All = new();
        public bool Local=true, ThrowLocal, ThrowMode, isActiveAndEnabled=true;
        public int LocalReads, ModeReads, Writes;
        public PlayerCameraMode Current = PlayerCameraMode.Gameplay;
        public bool IsLocalPlayerCamera { get { LocalReads++; return ThrowLocal ? throw new Exception("local fault") : Local; } }
        public PlayerCameraMode Mode { get { ModeReads++; return ThrowMode ? throw new Exception("mode fault") : Current; } }
        public void SetCameraMode(PlayerCameraMode mode) { Writes++; Current=mode; }
        private ThirdPersonCameraConfig _config;
        public int FailConfigWrites;
        public ThirdPersonCameraConfig ThirdPersonConfig
        {
            get => _config;
            set { if (FailConfigWrites>0) { FailConfigWrites--; throw new Exception("config setter fault"); } _config=value; }
        }
        public UnityEngine.Object Camera = new();
        public Transform Target = new();
        public float CinematicWeight;
        public PlayerControllerView m_playerControllerView = new();
        public bool IsTargetingEnemy() => false;
        public Vector3 ApplyCollisionConstraints(Vector3 center, Vector3 candidate) => candidate;
    }
    public class ThirdPersonCameraConfig : ScriptableObject
    {
        public bool EnableThirdPersonCamera, UseCustomFOV, DisableDOF, DisableFaderGroups, DisableCurvedWorld, UseDirectInput, EnableAutoCenter, EnableViewportFraming;
        public float DefaultDistance, DefaultHeight, LookAtHeight, MinDistance, MaxDistance, MouseSensitivityX, MouseSensitivityY, ThirdPersonFOV, CombatDistance, CombatHeight, CombatLookAtHeight, MovementLagSpeed, HorizontalLagMultiplier, RotationLagSpeed, GamepadSensitivityX, GamepadSensitivityY, MinPitch, MaxPitch, AutoCenterDelay, AutoCenterSpeed, RecentInputThreshold, CollisionRadius, CollisionSmoothTime, CharacterPositionSmoothSpeed, CharacterPositionSmoothSpeedTowardCamera, CharacterRotationSmoothSpeed, PositionSmoothBlendSpeed, EdgeViewportThreshold, ViewportFramingStrength, TargetingFollowSpeedMultiplier, TargetingFollowSmoothTime, ThirdPersonHardLockMaxDistance, ThirdPersonSoftLockMaxDistance, CombatTransitionSpeed, LockOnLookBlendSpeed, LockOnBlendDuration;
        public LayerMask CollisionLayers; public Vector3 LockOnOffset;
    }
}
namespace MelonLoader
{
    public class MelonMod
    {
        public TestLog LoggerInstance = new(); public HarmonyLib.Harmony HarmonyInstance;
        public virtual void OnApplicationQuit() { } public virtual void OnInitializeMelon() { } public virtual void OnLateInitializeMelon() { }
        public virtual void OnUpdate() { } public virtual void OnDeinitializeMelon() { }
        public void Unregister(string m, bool silent) { }
    }
    public class TestLog
    {
        public readonly List<string> Lines = new();
        public void Msg(string s) => Lines.Add(s); public void Error(string s) => Lines.Add(s); public void Warning(string s) => Lines.Add(s);
    }
    public class MelonPreferences_Entry<T> { public T Value; }
    public class Category { public MelonPreferences_Entry<T> CreateEntry<T>(string n,T value,string description) => new(){Value=value}; }
    public static class MelonPreferences
    {
        public static void Save() { } public static Category CreateCategory(string a,string b) => new();
        public static MelonPreferences_Entry<T> GetEntry<T>(string a,string b) => null;
    }
    public class MelonInfoAttribute : Attribute { public MelonInfoAttribute(Type t,string n,string v,string a){} }
    public class MelonGameAttribute : Attribute { public MelonGameAttribute(string a,string b){} }
    public class MelonAdditionalDependenciesAttribute : Attribute { public MelonAdditionalDependenciesAttribute(string a){} }
}
namespace MelonLoader.Utils { public static class MelonEnvironment { public static string UserDataDirectory => throw new NotSupportedException(); } }
namespace HarmonyLib
{
    public class Harmony { public Harmony(string n){} public void Patch(System.Reflection.MethodInfo m,HarmonyMethod prefix,HarmonyMethod postfix){} public void UnpatchSelf(){} }
    public class HarmonyMethod { public HarmonyMethod(System.Reflection.MethodInfo m){} }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays { public class Il2CppReferenceArray<T> { } }
namespace Nrfw { public static class ExcavationModeGate { public static bool Check(Action<string> f) => true; } }
namespace ThirdPerson { public static class ThirdPersonBuildGuard { public static void Verify(string s,Action<string> f) => throw new NotSupportedException(); } }
