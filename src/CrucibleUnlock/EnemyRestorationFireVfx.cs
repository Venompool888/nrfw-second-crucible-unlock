using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppMoon.Timeline;
using Il2CppMoon.Wwise;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using UObject = UnityEngine.Object;

namespace CrucibleUnlock
{
    // Visual-only fire VFX companion for Room 3's inquisitorBruiserFlameThrowerData.
    // Reuses shipped inquisitorFireZoneCascadeView particles & light while stripping
    // cascade simulation, timeline and audio components. No new Harmony hooks.
    internal static class EnemyRestorationFireVfx
    {
        private const int MaxVfxNodes = 256;
        private sealed class TrackedActor
        {
            internal HumanoidEnemyView Owner;
            internal GameObject VfxRoot;
            internal ParticleSystem[] Particles;
            internal bool Active;
            internal readonly VisualCloneAttempt Budget = new();
        }

        private static RuntimeAssetResolutionContext _context;
        private static PoolingSystem _pool;
        private static Func<GameObject> _readTemplate;
        private static GameObject _templateRoot;
        private static readonly Dictionary<IntPtr, TrackedActor> Actors = new Dictionary<IntPtr, TrackedActor>();
        private static readonly Queue<TrackedActor> Retired = new();
        private static int _reportedReady, _reportedActivated, _reportedError;

        internal static bool Ensure(RuntimeAssetResolutionContext ctx)
        {
            while (Retired.Count != 0) DestroyVisualClone(Retired.Dequeue());
            if (ctx == null) return false;
            var pool = PoolingSystem.Active;
            if (pool == null || pool.m_prefabs == null) return false;
            if (_context != null && (_context.Pointer != ctx.Pointer || _pool?.Pointer != pool.Pointer))
                StopWithoutUnityReads();

            if (_templateRoot != null && _templateRoot.Pointer != IntPtr.Zero) return true;

            if (_readTemplate == null)
            {
                var prefabRef = new PooledPrefabRef();
                var guid = prefabRef.Guid;
                guid.m_data1 = EnemyRestorationFireVfxPolicy.FireCascadePrefabData1;
                guid.m_data2 = EnemyRestorationFireVfxPolicy.FireCascadePrefabData2;
                prefabRef.Guid = guid;
                if (!pool.TryResolvePrefab(prefabRef, out int index) || index < 0 || index >= pool.m_prefabs.Length)
                    return false;
                var entry = pool.m_prefabs[index];
                if (string.IsNullOrWhiteSpace(entry.LoadKey)) return false;
                var op = pool.LoadOpCreate(entry.LoadKey);
                _context = ctx;
                _pool = pool;
                _readTemplate = () =>
                {
                    if (!pool.LoadOpDone(op)) return null;
                    return op.Result;
                };
            }

            var root = _readTemplate();
            if (root == null) return false;
            _templateRoot = root;
            if (Interlocked.Exchange(ref _reportedReady, 1) == 0)
                TrialRepairLog.Write("[enemy-vfx] room3 fire cascade template ready: " + root.name);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RegisterOwner(HumanoidEnemyView owner, GameObject weaponClone,
            EnemyItemDataBaseAsset item, bool mainHand, EnemyRestorationCatalog catalog)
        {
            if (!mainHand || !EnemyRestorationRuntime.CurrentViewsReady ||
                ReferenceEquals(owner, null) || ReferenceEquals(weaponClone, null) ||
                ReferenceEquals(item, null) || ReferenceEquals(catalog, null) ||
                owner.Pointer == IntPtr.Zero)
                return;

            if (!EnemyRestorationOwnerScope.TryGetProfile(owner, catalog, out var profile) ||
                profile == null || !string.Equals(profile.Key, EnemyRestorationFireVfxPolicy.TargetProfileKey, StringComparison.Ordinal))
                return;

            if (Actors.ContainsKey(owner.Pointer)) return;
            Actors.Add(owner.Pointer, new TrackedActor { Owner = owner });
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Pump()
        {
            if (!EnemyRestorationRuntime.CurrentViewsReady || _templateRoot == null || Actors.Count == 0)
                return;

            List<IntPtr> stale = null;
            foreach (var pair in Actors)
            {
                var actor = pair.Value;
                var owner = actor.Owner;
                try
                {
                if (ReferenceEquals(owner, null) || owner.Pointer == IntPtr.Zero || !owner.IsBoundToEntity)
                {
                    if (actor.VfxRoot != null)
                        try { actor.VfxRoot.SetActive(false); } catch { }
                    actor.Active = false;
                    stale ??= new List<IntPtr>();
                    stale.Add(pair.Key);
                    continue;
                }

                    var actionView = owner.CurrentActionLayerActionView;
                    long actionGuid = actionView?.QuantumAsset?.AssetGuid.Value ?? 0;
                    float actionTime = actionView != null ? actionView.ActionViewTime : 0f;
                    bool shouldRun = EnemyRestorationFireVfxPolicy.ShouldBeActive(actionGuid, actionTime);

                    if (shouldRun && actor.VfxRoot == null && actor.Budget.TryBegin(Environment.TickCount64))
                        CreateVisualClone(actor);

                    if (shouldRun != actor.Active && actor.VfxRoot != null)
                    {
                        SetVisualActive(actor, shouldRun);
                        if (shouldRun && Interlocked.Exchange(ref _reportedActivated, 1) == 0)
                            TrialRepairLog.Write("[enemy-vfx] room3 flamethrower fire VFX activated; actor=0x" +
                                owner.Pointer.ToInt64().ToString("X"));
                    }
                }
                catch (Exception error)
                {
                    ReportError(error);
                }
            }

            if (stale != null)
                for (int i = 0; i < stale.Count; ++i)
                    if (Actors.TryGetValue(stale[i], out var actor))
                    {
                        DestroyVisualClone(actor);
                        Actors.Remove(stale[i]);
                    }
        }

        private static void CreateVisualClone(TrackedActor actor)
        {
            var copy = UObject.Instantiate(_templateRoot, actor.Owner.transform, false);
            if (copy == null) return;
            VisualCloneAttempt.Prepare(copy, root =>
            {
                root.SetActive(false);
                root.name = "NRFW_Room3FlameThrowerVfx";
                root.transform.localPosition = new Vector3(0f, 1.3f, 2.3f);
                root.transform.localRotation = Quaternion.identity;
                root.transform.localScale = new Vector3(1.15f, 1.15f, 1.15f);
                StripNonVisualComponents(root);
                actor.Particles = CollectParticles(root);
                actor.VfxRoot = root;
                actor.Active = false;
            }, root => UObject.Destroy(root));
        }

        private static void StripNonVisualComponents(GameObject root)
        {
            var stack = new Stack<Transform>();
            stack.Push(root.transform);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxVfxNodes)
            {
                var current = stack.Pop();
                if (ReferenceEquals(current, null)) continue;
                var go = current.gameObject;
                DestroyAllOfType(go, Il2CppType.Of<SingleInstanceCascadeView>());
                DestroyAllOfType(go, Il2CppType.Of<MoonTimeline>());
                DestroyAllOfType(go, Il2CppType.Of<ReactiveForceAnimator>());
                DestroyAllOfType(go, Il2CppType.Of<WwiseSoundAnimator>());
                DestroyAllOfType(go, Il2CppType.Of<SoundHost>());
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (!ReferenceEquals(child, null)) stack.Push(child);
                }
            }
        }

        private static void DestroyAllOfType(GameObject go, Il2CppSystem.Type type)
        {
            var comps = go.GetComponents(type);
            if (comps == null) return;
            for (int i = 0; i < comps.Length; ++i)
            {
                var comp = comps[i];
                if (comp != null) UObject.Destroy(comp);
            }
        }

        private static ParticleSystem[] CollectParticles(GameObject root)
        {
            var list = new List<ParticleSystem>();
            var psType = Il2CppType.Of<ParticleSystem>();
            var stack = new Stack<Transform>();
            stack.Push(root.transform);
            int visited = 0;
            while (stack.Count > 0 && ++visited <= MaxVfxNodes)
            {
                var current = stack.Pop();
                if (ReferenceEquals(current, null)) continue;
                var comps = current.gameObject.GetComponents(psType);
                if (comps != null)
                {
                    for (int i = 0; i < comps.Length; ++i)
                    {
                        var ps = comps[i]?.TryCast<ParticleSystem>();
                        if (ps != null) list.Add(ps);
                    }
                }
                int childCount = current.childCount;
                for (int i = 0; i < childCount; ++i)
                {
                    var child = current.GetChild(i);
                    if (!ReferenceEquals(child, null)) stack.Push(child);
                }
            }
            return list.ToArray();
        }

        private static void SetVisualActive(TrackedActor actor, bool active)
        {
            actor.Active = active;
            if (actor.VfxRoot == null) return;
            if (active)
            {
                if (!actor.VfxRoot.activeSelf) actor.VfxRoot.SetActive(true);
                if (actor.Particles != null)
                    for (int i = 0; i < actor.Particles.Length; ++i)
                        actor.Particles[i]?.Play(true);
            }
            else
            {
                if (actor.Particles != null)
                    for (int i = 0; i < actor.Particles.Length; ++i)
                        actor.Particles[i]?.Stop(true);
                if (actor.VfxRoot.activeSelf) actor.VfxRoot.SetActive(false);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Release(EntityView owner)
        {
            if (owner == null || !Actors.TryGetValue(owner.Pointer, out var actor)) return;
            DestroyVisualClone(actor);
            Actors.Remove(owner.Pointer);
        }

        private static void DestroyVisualClone(TrackedActor actor)
        {
            actor.Active = false;
            if (actor.VfxRoot != null)
            {
                try { actor.VfxRoot.SetActive(false); } catch { }
                try { UObject.Destroy(actor.VfxRoot); } catch { }
                actor.VfxRoot = null;
            }
            actor.Particles = null;
        }

        internal static void StopWithoutUnityReads()
        {
            foreach (var actor in Actors.Values) if (!ReferenceEquals(actor.VfxRoot, null)) Retired.Enqueue(actor);
            Actors.Clear();
            _context = null;
            _pool = null;
            _readTemplate = null;
            _templateRoot = null;
            _reportedReady = 0;
            _reportedActivated = 0;
            Interlocked.Exchange(ref _reportedError, 0);
        }

        internal static void ReportError(Exception error)
        {
            if (Interlocked.Exchange(ref _reportedError, 1) == 0)
                TrialRepairLog.Write("[enemy-vfx] room3 flamethrower VFX failed: " + error);
        }
    }
}
