using Il2CppQuantum;
using Il2CppPhoton.Deterministic;

namespace UnityEngine
{
    public class Object
    {
        private static int _next;
        public IntPtr Pointer = new(++_next);
        public bool Destroyed;
        public static Object Instantiate(Object original)
        {
            var clone = (Object)original.MemberwiseClone(); clone.Pointer = new(++_next); return clone;
        }
        public T TryCast<T>() where T : Object => this as T;
        public static void Destroy(Object obj) => obj.Destroyed = true;
    }
}
namespace Il2Cppframeworks.session { public class Session : UnityEngine.Object { public Game Game = new(); public bool IsOnline, IsOffline = true; } }
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> : IEnumerable<T>
    {
        private readonly T[] _data;
        public Il2CppReferenceArray(int n) => _data = new T[n];
        public int Length => _data.Length;
        public T this[int i] { get => _data[i]; set => _data[i] = value; }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)_data).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
namespace Il2CppPhoton.Deterministic { public struct FP { public long RawValue; public static FP FromFloat_UNSAFE(float n) => new() { RawValue = (long)(n * 65536) }; } }
namespace Il2CppMoon.Forsaken.Survival
{
    public class SurvivalModeConfig : UnityEngine.Object
    {
        public static SurvivalModeConfig Instance = new();
        public bool m_activateHungerSystem, m_activateTimeOfDayImmediately, m_enablePermadeath, m_enableLimitedRespawn,
            m_dropInventoryOnDeath, m_oneChanceDeathBag, m_disableWhispers, m_disablePreplacedBonfires, m_autoOpenStoryTimelines,
            m_progressAdjustDanger, m_factionProgressionEnabled, m_factionRotateOnlyWhenFogged, m_disableSafeHavensInSurvival,
            m_enableQuestStateProgression, m_quantumDebugLogs;
        public int m_maxRespawnAttempts, m_progressUpdateSeconds, m_progressFullRampMinutes, m_progressMaxDangerBump, m_factionRotationMinutes;
        public float m_hungerDecayRate, m_maxHungerCapacity, m_starvationThreshold, m_starvationDamageRate, m_combatHungerMultiplier,
            m_movementHungerMultiplier, m_restingHungerMultiplier, m_respawnHungerRefillFraction, m_startTimeOfDay, m_survivalPlacementPrecision;
    }
    public static class SurvivalModeAPI
    {
        public static int Calls; public static bool Throw;
        public static void InitializeSurvivalMode(Frame f) { Calls++; if (Throw) throw new InvalidOperationException("partial initialization"); }
    }
}
namespace Il2CppMoon.TheLoop
{
    public class ViewFrame
    {
        public static ViewFrame Active;
        public bool IsDisposed, ThrowPlayers;
        public Frame Frame;
        public Frame GetQtn() => Frame;
        public LocalPlayers Local = new();
        public (int, LocalPlayers) Players => ThrowPlayers ? throw new InvalidOperationException("Players") : (0, Local);
    }
    public class LocalPlayers
    {
        public ulong Raw = 42;
        public bool TryGetBoundHeroEntity(out EntityRef hero) { hero = new() { Raw = Raw }; return Raw != 0; }
    }
}
namespace Il2CppQuantum
{
    public class RealmContents { public string RealmName; }
    public class SimulationConfig { }
    public class RuntimeConfig : UnityEngine.Object { public RuntimeConfigUserData User = new(); }
    public class RuntimeConfigUserData
    {
        public bool SurvivalEnabled, SurvivalDropInventoryOnDeath, SurvivalOneChanceDeathBag, SurvivalAutoOpenStoryTimelines,
            SurvivalProgressAdjustDanger, SurvivalFactionProgressionEnabled, SurvivalFactionRotateOnlyWhenFogged,
            SurvivalDisableSafeHavens, SurvivalQuestStateProgressionEnabled, SurvivalDebugLogs;
        public int SurvivalProgressUpdateSeconds, SurvivalProgressFullRampMinutes, SurvivalProgressMaxDangerBump, SurvivalFactionRotationMinutes;
        public FP SurvivalRespawnHungerRefillFraction, SurvivalHungerCapacity, SurvivalHungerDecayPerSecond, SurvivalCombatMultiplier,
            SurvivalMovementMultiplier, SurvivalRestingMultiplier, SurvivalStarvationThresholdPoints, SurvivalStarvationDamagePerSecond, SurvivalPlacementPrecision;
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<SurvivalQuestStateThresholdConfig> SurvivalQuestStateThresholds;
    }
    public class SurvivalQuestStateThresholdConfig { public long QuestAssetId; public int MinAverageLevel; public bool CompleteQuest; }
    public class SystemBase
    {
        public Type GetIl2CppType() => GetType(); public SystemBase[] _children;
        public bool IsEnabledInHierarchy(Frame f) => true; public void Enable(Frame f) { }
    }
    public class SurvivalProgressionSystem : SystemBase { }
    public class SurvivalQuestProgressionSystem : SystemBase { }
    public class Game : UnityEngine.Object { public bool IsOffline = true; }
    public struct EntityRef { public ulong Raw; public bool IsValid => Raw != 0; }
    public struct Damage { } public struct DamageResponse { }
    public struct QBoolean { public int Value; }
    public struct SurvivalHungerComponent { public QBoolean IsInitialized; public FP SurvivalHunger, MaxSurvivalHunger; }
    public class Frame
    {
        public RuntimeConfig RuntimeConfig;
        public Game Current = new();
        public bool ThrowGame, ThrowVerified, Verified = true, EntityExists = true;
        public int VerifiedReads;
        public Game Game => ThrowGame ? throw new InvalidOperationException("Game") : Current;
        public bool IsVerified { get { VerifiedReads++; return ThrowVerified ? throw new InvalidOperationException("IsVerified") : Verified; } }
        public int Number;
        public bool Exists(EntityRef e) => EntityExists;
        public bool Has(EntityRef e, int index) => false;
        public unsafe void* GetPointer(EntityRef e, int index) => null;
        public PlagueSystem PlagueSystem = new();
    }
    public enum StreamingNodeKind { Chunk, Area }
    public class Node { public string Name = "Area"; public int BaseDangerLevel = 1, MaxDangerLevel = 3; }
    public static class StreamingAPI { public static Node GetNodeContainingEntity(Frame f, EntityRef hero, StreamingNodeKind kind) => new(); }
    public class PlagueSystem { public int GetDangerLevelForNode(Frame f, Node n) => 2; }
    public static class ComponentTypeId { public static int GetComponentIndex(string _) => 1; }
}
namespace Survival
{
    public abstract class FakeMod { public virtual void OnUpdate() {} public virtual void OnLateUpdate() {} public virtual void OnDeinitializeMelon() {} }
}
namespace UnityEngine
{
    public class Transform { }
    public class RectTransform : Transform { }
    public struct Color { public Color(float r, float g, float b, float a) { } public static Color white, red, green; }
}
namespace UnityEngine.UI
{
    public class Graphic { public UnityEngine.RectTransform rectTransform = new(); public UnityEngine.Transform transform => rectTransform; public UnityEngine.Color color; }
    public class Text : Graphic { public string text; public bool supportRichText; }
    public class Image : Graphic { }
}
namespace Nrfw.Ui
{
    using UnityEngine;
    using UnityEngine.UI;
    internal class UguiCanvasRoot
    {
        public static bool Visible, Throw;
        public RectTransform RootRect = new(); public bool IsAlive = true;
        public void SetVisible(bool v) { if (Throw) throw new InvalidOperationException("canvas"); Visible = v; }
        public void Destroy() { IsAlive = false; Visible = false; }
    }
    internal static class UguiCanvasHelper
    {
        internal const int AlignUpperLeft = 0;
        internal static int Created;
        internal static UguiCanvasRoot CreateOverlayCanvas(string name, int order, bool interactive)
        { if (interactive) throw new Exception("HUD must not capture input"); Created++; return new(); }
        internal static Image CreatePanel(Transform parent, string name, Color color) => new();
        internal static Text CreateText(Transform parent, string name, string text, int size, Color color, int align, bool wrap) => new();
        internal static void AnchorTopLeft(RectTransform rt, float x, float y, float w, float h) { }
        internal static void StretchFull(RectTransform rt, float l, float t, float r, float b) { }
    }
}
