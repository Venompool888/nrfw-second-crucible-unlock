using System;
using System.Collections.Generic;
using System.Linq;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using UnityEngine;

internal static class Program
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        ++_checks;
    }

    private static int Main()
    {
        var catalog = EnemyRestorationCatalog.Load();
        Check(EnemyRestorationAppearancePolicy.ValidateCatalogCoverage(catalog, out string err),
            "14-profile catalog baseline coverage: " + err);

        // 1. Positive audit of all 14 profiles (including 3 dead-tide humanoids marked borrowed)
        var ctx = new RuntimeAssetResolutionContext();
        Core.ResourceManager = new FakeResourceManager();
        foreach (var p in catalog.Profiles)
        {
            EnemyRestorationAppearancePolicy.TryGetBaseline(p.Key, out var b);
            var root = new GameObject { name = p.PrefabName };
            if (!p.IsGeneric)
            {
                var humanoid = new HumanoidView();
                if (p.Index % 2 == 0)
                    humanoid.AvatarView = new HumanoidViewAvatar { name = b.ExpectedAvatar };
                else
                {
                    var child = new GameObject { name = "AvatarChild" };
                    child.AvatarComp = new CharacterViewAvatar { name = b.ExpectedAvatar };
                    root.Children.Add(child.transform);
                }
                root.Humanoid = humanoid;
            }
            var configs = new Il2CppReferenceArray<IEntityViewSettings>(b.ExpectsCostumeConfigs ? 1 : 0);
            if (b.ExpectsCostumeConfigs) configs[0] = new HumanoidCostumeSettings();
            var wrapper = new EntityViewDataAsset { ViewConfigs = configs };
            EnemyRestorationViews.Snapshots[p.Key] = (root, wrapper);
        }

        EnemyRestorationAppearanceAudit.EnsureAndAudit(ctx, catalog);
        Check(TrialRepairLog.Logs.Count == 14, "All 14 profiles emit one structured appearance log");
        Check(TrialRepairLog.Logs.Count(l => l.Contains("result=borrowed;") && l.Contains(EnemyRestorationAppearancePolicy.DeadTideBorrowedTag)) == 3,
            "Exactly 3 dead-tide humanoids emit borrowed status with 原生套装借用 / 待考");
        Check(TrialRepairLog.Logs.Count(l => l.Contains("result=ok;")) == 11,
            "Other 11 profiles emit result=ok");
        foreach (var p in catalog.Profiles)
        {
            Check(TrialRepairLog.Logs.Any(l =>
                    l.StartsWith("[enemy-appearance] key=" + p.Key + ";", StringComparison.Ordinal) &&
                    l.Contains("; npc=") && l.Contains("; view=") && l.Contains("; avatar=") &&
                    l.Contains("; costume=") && l.Contains("; result=") && l.Contains("; reason=")),
                "Structured fields complete for " + p.Key);
        }

        // 2. Idempotent repeat call on same context/manager emits no duplicate logs
        EnemyRestorationAppearanceAudit.EnsureAndAudit(ctx, catalog);
        Check(TrialRepairLog.Logs.Count == 14, "Same context/manager does not duplicate appearance audit logs");

        // 3. Local failure isolation: missing snapshot, missing avatar, missing costume, and exception never throw out
        EnemyRestorationAppearanceAudit.StopWithoutUnityReads();
        TrialRepairLog.Logs.Clear();
        EnemyRestorationViews.Snapshots.Remove("inquisitor_halberd"); // snapshot unavailable
        EnemyRestorationViews.Snapshots["inquisitor_greatsword"].Root.Humanoid = new HumanoidView(); // missing avatar
        EnemyRestorationViews.Snapshots["inquisitor_greatsword"].Root.Children.Clear();
        EnemyRestorationViews.Snapshots["inquisitor_double_daggers"].Wrapper.ViewConfigs = new Il2CppReferenceArray<IEntityViewSettings>(0); // missing costume
        EnemyRestorationViews.Snapshots["brute_female"].Root.name = ""; // missing generic root name
        EnemyRestorationViews.ThrowForKey = "dead_tide_bruiser"; // exception on one profile

        EnemyRestorationAppearanceAudit.EnsureAndAudit(ctx, catalog);
        Check(TrialRepairLog.Logs.Count == 14, "Local failures on individual profiles do not abort remaining profiles");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=inquisitor_halberd;") && l.Contains("result=fallback;") && l.Contains("reason=snapshot_unavailable")),
            "Missing snapshot falls back locally");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=inquisitor_greatsword;") && l.Contains("result=fallback;") && l.Contains("reason=avatar_component_missing")),
            "Missing avatar falls back locally");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=inquisitor_double_daggers;") && l.Contains("result=fallback;") && l.Contains("reason=missing_humanoid_costume_settings")),
            "Missing costume falls back locally");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=brute_female;") && l.Contains("result=fallback;") && l.Contains("reason=missing_generic_root")),
            "Generic profile with missing root name falls back locally");
        Check(TrialRepairLog.Logs.Any(l => l.Contains("key=dead_tide_bruiser;") && l.Contains("result=fallback;") && l.Contains("reason=exception:InvalidOperationException:Injected snapshot failure")),
            "Thrown exception on one profile is caught locally as fallback");

        // 3b. Context / ResourceManager switch without explicit StopWithoutUnityReads triggers fresh re-audit
        TrialRepairLog.Logs.Clear();
        EnemyRestorationViews.ThrowForKey = null;
        Core.ResourceManager = new FakeResourceManager();
        var ctx2 = new RuntimeAssetResolutionContext();
        EnemyRestorationAppearanceAudit.EnsureAndAudit(ctx2, catalog);
        Check(TrialRepairLog.Logs.Count == 14, "Switching context/ResourceManager without StopWithoutUnityReads triggers re-audit");

        // 4. Outer ReportError logs fallback once per reset and never touches Unity after StopWithoutUnityReads
        EnemyRestorationAppearanceAudit.ReportError(new InvalidOperationException("boom"));
        EnemyRestorationAppearanceAudit.ReportError(new InvalidOperationException("boom2"));
        Check(TrialRepairLog.Logs.Count(l => l.Contains("key=*;") && l.Contains("result=fallback;")) == 1,
            "Outer ReportError emits once per session");

        EnemyRestorationAppearanceAudit.StopWithoutUnityReads();
        EnemyRestorationViews.ThrowForKey = null;
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a =>
            a.GetName().Name.StartsWith("Il2Cpp", StringComparison.OrdinalIgnoreCase) ||
            a.GetName().Name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)),
            "No game/Unity/IL2CPP assemblies loaded");

        Console.WriteLine("PASS: " + _checks + " enemy restoration appearance audit checks; no game assemblies loaded.");
        return 0;
    }
}

namespace CrucibleUnlock
{
    internal static class TrialRepairLog
    {
        public static readonly List<string> Logs = new List<string>();
        public static void Write(string msg) => Logs.Add(msg);
    }

    internal static class EnemyRestorationViews
    {
        public static readonly Dictionary<string, (GameObject Root, EntityViewDataAsset Wrapper)> Snapshots =
            new Dictionary<string, (GameObject, EntityViewDataAsset)>(StringComparer.Ordinal);
        public static string ThrowForKey;

        internal static bool TryGetAuditSnapshot(RuntimeAssetResolutionContext ctx, string key, out GameObject root, out EntityViewDataAsset wrapper)
        {
            if (string.Equals(key, ThrowForKey, StringComparison.Ordinal))
                throw new InvalidOperationException("Injected snapshot failure");
            if (ctx != null && Snapshots.TryGetValue(key, out var item))
            {
                root = item.Root;
                wrapper = item.Wrapper;
                return true;
            }
            root = null;
            wrapper = null;
            return false;
        }
    }
}

namespace Il2CppInterop.Runtime
{
    public static class Il2CppType { public static Type Of<T>() => typeof(T); }
}

namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T>
    {
        private readonly T[] _items;
        public Il2CppReferenceArray(int len) => _items = new T[len];
        public int Length => _items.Length;
        public T this[int i] { get => _items[i]; set => _items[i] = value; }
    }
}

public class FakeNative
{
    private static long _next;
    public IntPtr Pointer { get; } = new IntPtr(System.Threading.Interlocked.Increment(ref _next));
    public T TryCast<T>() where T : class => this as T;
}

namespace UnityEngine
{
    public class Object : FakeNative { public string name; }
    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject?.transform;
    }
    public class Transform : Component
    {
        public readonly List<Transform> Children = new List<Transform>();
        public int childCount => Children.Count;
        public Transform GetChild(int index) => Children[index];
    }
    public class GameObject : Object
    {
        public readonly Transform transform;
        public List<Transform> Children => transform.Children;
        public HumanoidView Humanoid;
        public CharacterViewAvatar AvatarComp;
        public GameObject() { transform = new Transform { gameObject = this }; }
        public Component GetComponent(Type t)
        {
            if (t == typeof(HumanoidView) || t == typeof(CharacterView)) return Humanoid;
            if (t == typeof(CharacterViewAvatar)) return AvatarComp;
            return null;
        }
    }
}

namespace Il2CppMoon.Forsaken
{
    public static class Core { public static FakeResourceManager ResourceManager; }
    public class FakeResourceManager : FakeNative { }
    public class CharacterViewAvatar : UnityEngine.Component { }
    public class HumanoidViewAvatar : CharacterViewAvatar { }
    public class CharacterView : UnityEngine.Component { public CharacterViewAvatar CharacterAvatarView { get; set; } }
    public class HumanoidView : CharacterView { public HumanoidViewAvatar AvatarView { get; set; } }
    public class HumanoidCostumeSettings : FakeNative, Il2Cpp.IEntityViewSettings { }
}

namespace Il2Cpp
{
    public interface IEntityViewSettings { T TryCast<T>() where T : class; }
    public class EntityViewDataAsset : FakeNative
    {
        public Il2CppReferenceArray<IEntityViewSettings> ViewConfigs;
    }
    public class RuntimeAssetResolutionContext : FakeNative { }
}
