using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppMoon.Pooling;
using Il2CppQuantum;
using UnityEngine;

namespace CrucibleUnlock
{
    // Main-thread bridge for canonical private simulation weapons. Source assets
    // and prefabs remain read-only; only our wrappers and resolver entries are new.
    internal static class EnemyRestorationWeaponViews
    {
        private sealed class Entry
        {
            public int Index;
            public string Key, Path;
            public long Guid, SourceGuid;
            public EnemyWeaponData Data;
            public EnemyWeaponDataAsset Source, Wrapper;
            public PooledPrefabRef Prefab;
            public GameObject Root;
        }
        private sealed class Owner
        {
            public RuntimeAssetResolutionContext Context;
            public IntPtr Assets, Wrappers, Pool;
            public int ProfileCount;
            public List<Entry> Entries;
        }
        private sealed class Load
        {
            public RuntimeAssetResolutionContext Context;
            public PoolingSystem Pool;
            public string LoadKey;
            public Func<GameObject> Read;
        }
        private static readonly Dictionary<IntPtr, Owner> Owners = new Dictionary<IntPtr, Owner>();
        // Independent Addressables references survive pool pruning. At most three
        // distinct weapon roots per context/pool are retained until the resolver is
        // retired by a resource manager reset (KeepContext).
        private static readonly Dictionary<(IntPtr Context, IntPtr Pool, int Index), Load> Loads = new();

        private sealed record Validated(IntPtr Context, EnemyRestorationCatalog Catalog, EnemyRestorationProfile[] Profiles, EnemyWeaponData[] Weapons);
        private static volatile Validated _validated;

        public static void StopWithoutUnityReads() => _validated = default;

        // T-143: called by the root module after a resource manager reset, like
        // EnemyRestorationViews.KeepContext. Retired resolvers' ownership records and
        // root loads are dropped (managed references only; no Unity read or destroy).
        internal static void KeepContext(IntPtr context)
        {
            _validated = default;
            Owners.TryGetValue(context, out var current);
            Owners.Clear();
            if (current != null) Owners.Add(context, current);
            var retired = new List<(IntPtr Context, IntPtr Pool, int Index)>();
            foreach (var key in Loads.Keys)
                if (key.Context != context) retired.Add(key);
            foreach (var key in retired) Loads.Remove(key);
        }

        // Unity main thread only: retire owned weapon registrations from a reused resolver
        // before binding a new simulation session's dynamic EnemyWeaponData pointers.
        internal static void RetireContext(RuntimeAssetResolutionContext ctx)
        {
            _validated = default;
            if (ctx == null) return;
            var activePool = PoolingSystem.Active?.Pointer ?? IntPtr.Zero;
            var staleLoads = new List<(IntPtr Context, IntPtr Pool, int Index)>();
            foreach (var key in Loads.Keys)
                if (key.Context == ctx.Pointer && (activePool == IntPtr.Zero || key.Pool != activePool))
                    staleLoads.Add(key);
            foreach (var key in staleLoads) Loads.Remove(key);
            if (!Owners.TryGetValue(ctx.Pointer, out var owner)) return;
            RequireCaches(ctx);
            var errors = new List<Exception>();
            ReleaseEntries(ctx, owner.Entries, errors, pruneReleased: true, stage: "retirement");
            if (owner.Entries.Count == 0) Owners.Remove(ctx.Pointer);
            if (errors.Count == 1) throw errors[0];
            if (errors.Count > 1) throw new AggregateException("Enemy weapon view retirement failed.", errors);
        }

        public static bool Ensure(RuntimeAssetResolutionContext ctx, EnemyRestorationCatalog catalog, EnemyWeaponData[] canonicalWeapons,
            bool publishedSnapshot = false)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (catalog?.Profiles == null || catalog.Profiles.Length == 0 || canonicalWeapons == null ||
                canonicalWeapons.Length != catalog.Profiles.Length)
                throw new InvalidOperationException("Canonical enemy weapon snapshot is incomplete.");
            var pointer = ctx.Pointer;
            var generation = _validated;
            if (publishedSnapshot && generation != null && generation.Context == pointer && ReferenceEquals(generation.Catalog, catalog) &&
                ReferenceEquals(generation.Profiles, catalog.Profiles) && ReferenceEquals(generation.Weapons, canonicalWeapons) &&
                Owners.TryGetValue(pointer, out var cached))
            {
                // The manager publishes immutable canonical arrays. Native caches and pool contents are still live.
                ValidateOwned(ctx, catalog.Profiles.Length, null, cached);
                return true;
            }
            _validated = default;
            RequireCaches(ctx);
            var weapons = (EnemyWeaponData[])canonicalWeapons.Clone();
            var pointers = new HashSet<IntPtr>();
            var guids = new HashSet<long>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var expected = new List<Entry>();
            for (int i = 0; i < weapons.Length; ++i)
            {
                var p = catalog.Profiles[i];
                if (p == null || p.Index != i || string.IsNullOrWhiteSpace(p.Key))
                    throw new InvalidOperationException("Enemy weapon profile identity mismatch at index " + i);
                if (!p.HasPrivateWeapon)
                {
                    if (weapons[i] != null) throw new InvalidOperationException("Unexpected private enemy weapon: " + p.Key);
                    continue;
                }
                var data = weapons[i];
                long sourceGuid = p.PrivateWeaponSourceGuid;
                if (sourceGuid <= 0 || data == null || data.Pointer == IntPtr.Zero || data.Guid.Value != p.PrivateWeaponGuid ||
                    data.Path != p.Path("weapon") || ((ulong)data.Guid.Value >> 62) != 3 || !pointers.Add(data.Pointer) ||
                    !guids.Add(data.Guid.Value) || !paths.Add(data.Path))
                    throw new InvalidOperationException("Canonical enemy weapon identity mismatch: " + p.Key);
                expected.Add(new Entry { Index = i, Key = p.Key, Path = p.Path("weapon"), Guid = p.PrivateWeaponGuid,
                    SourceGuid = sourceGuid, Data = data });
            }
            if (Owners.TryGetValue(ctx.Pointer, out var owner))
            {
                ValidateOwned(ctx, catalog.Profiles.Length, expected, owner);
                if (publishedSnapshot) _validated = new(pointer, catalog, catalog.Profiles, canonicalWeapons);
                return true;
            }
            var pool = PoolingSystem.Active;
            if (expected.Count > 0 && (pool == null || pool.m_prefabs == null)) return false;
            foreach (var entry in expected)
            {
                var guid = new AssetGuid { Value = entry.Guid };
                if (ctx.m_assetByGuid.ContainsKey(guid) || ctx.m_loadedWrappers.ContainsKey(guid) ||
                    (ctx.m_wrappersBeingLoaded != null && ctx.m_wrappersBeingLoaded.ContainsKey(guid)))
                    throw new InvalidOperationException("Enemy weapon GUID already registered: " + entry.Path);
                if (!ctx.TryFindWrapperImpl(new AssetGuid { Value = entry.SourceGuid }, out var sourceBase, true)) return false;
                entry.Source = sourceBase?.TryCast<EnemyWeaponDataAsset>();
                if (entry.Source == null || entry.Source.AssetGuid.Value != entry.SourceGuid)
                    throw new InvalidOperationException("Enemy weapon source wrapper type/GUID mismatch: " + entry.Key);
                entry.Prefab = entry.Source.PrefabRef;
                if (!ReadRoot(ctx, pool, entry.Prefab, out entry.Root)) return false;
                VerifyRoot(entry.Root, entry.Key);
            }
            if (ctx.m_allAssets != null)
            {
                for (int i = 0; i < ctx.m_allAssets.Count; ++i)
                {
                    var asset = ctx.m_allAssets[i];
                    if (asset != null && (guids.Contains(asset.Guid.Value) || paths.Contains(asset.Path)))
                        throw new InvalidOperationException("Enemy weapon asset list collision: " + asset.Path);
                }
            }
            try
            {
                foreach (var entry in expected)
                {
                    entry.Wrapper = ScriptableObject.CreateInstance<EnemyWeaponDataAsset>();
                    if (entry.Wrapper == null) throw new InvalidOperationException("Cannot create enemy weapon wrapper.");
                    entry.Wrapper.name = entry.Path;
                    entry.Wrapper.hideFlags = HideFlags.DontSave;
                    entry.Wrapper.AssetGuid = new AssetGuid { Value = entry.Guid };
                    entry.Wrapper.PrefabRef = entry.Prefab;
                    ValidateEntry(entry);
                }
                foreach (var entry in expected)
                {
                    var guid = new AssetGuid { Value = entry.Guid };
                    // Never insert dynamic weapons into ctx.m_allAssets (static QDB enumeration).
                    ctx.m_assetByGuid.Add(guid, entry.Data);
                    ctx.m_loadedWrappers.Add(guid, entry.Wrapper);
                }
                owner = new Owner { Context = ctx, Assets = ctx.m_assetByGuid.Pointer, Wrappers = ctx.m_loadedWrappers.Pointer,
                    Pool = pool?.Pointer ?? IntPtr.Zero, ProfileCount = catalog.Profiles.Length, Entries = expected };
                ValidateOwned(ctx, catalog.Profiles.Length, expected, owner);
                var resolution = ctx.Cast<IAssetResolutionContext>();
                foreach (var entry in expected)
                    if (entry.Wrapper.Get(resolution)?.Pointer != entry.Data.Pointer || entry.Wrapper.AssetObject?.Pointer != entry.Data.Pointer)
                        throw new InvalidOperationException("Enemy weapon wrapper canonical lookup failed: " + entry.Path);
                Owners.Add(pointer, owner);
                if (publishedSnapshot) _validated = new(pointer, catalog, catalog.Profiles, canonicalWeapons);
                return true;
            }
            catch (Exception error)
            {
                var errors = new List<Exception> { error };
                Rollback(ctx, expected, errors);
                if (errors.Count > 1) throw new AggregateException("Enemy weapon registration/rollback failed.", errors);
                throw;
            }
        }

        private static bool Same(PooledPrefabRef a, PooledPrefabRef b) => a.Guid.m_data1 == b.Guid.m_data1 && a.Guid.m_data2 == b.Guid.m_data2;
        private static void RequireCaches(RuntimeAssetResolutionContext ctx)
        {
            if (ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null)
                throw new InvalidOperationException("Enemy weapon resolver caches are unavailable.");
        }
        private static void VerifyRoot(GameObject root, string key)
        {
            if (root == null || root.GetComponent(Il2CppType.Of<EnemyWeaponView>())?.TryCast<EnemyWeaponView>() == null)
                throw new InvalidOperationException("Enemy weapon pooled root lacks EnemyWeaponView: " + key);
        }
        private static bool HasWeaponView(GameObject root) =>
            root.GetComponent(Il2CppType.Of<EnemyWeaponView>())?.TryCast<EnemyWeaponView>() != null;

        private static Load BeginRootLoad(RuntimeAssetResolutionContext ctx, PoolingSystem pool, string loadKey)
        {
            var op = pool.LoadOpCreate(loadKey);
            return new Load { Context = ctx, Pool = pool, LoadKey = loadKey, Read = () => {
                if (!pool.LoadOpDone(op)) return null;
                var result = op.Result; // Asset result only, never activating LoadOpResult.
                if (result == null) throw new InvalidOperationException("Enemy weapon source root load failed: " + loadKey);
                return result;
            } };
        }
        private static bool ReadRoot(RuntimeAssetResolutionContext ctx, PoolingSystem pool, PooledPrefabRef prefab, out GameObject root)
        {
            root = null;
            var prefabs = pool.m_prefabs;
            if ((prefab.Guid.m_data1 == 0 && prefab.Guid.m_data2 == 0) ||
                !pool.TryResolvePrefab(prefab, out var index) || index < 0 || index >= prefabs.Length)
                throw new InvalidOperationException("Enemy weapon prefab is absent from current pool.");
            var native = prefabs[index];
            var instance = native.RootInstance;
            if (instance != null && !HasWeaponView(instance))
                throw new InvalidOperationException("Enemy weapon pooled root lacks EnemyWeaponView: pool-index=" + index);
            var loadKey = native.LoadKey;
            if (string.IsNullOrWhiteSpace(loadKey)) throw new InvalidOperationException("Enemy weapon prefab load key is missing.");
            var key = (ctx.Pointer, pool.Pointer, index);
            if (!Loads.TryGetValue(key, out var load))
            {
                load = BeginRootLoad(ctx, pool, loadKey);
                Loads.Add(key, load);
            }
            if (load.Context.Pointer != ctx.Pointer || load.Pool.Pointer != pool.Pointer || load.LoadKey != loadKey)
                throw new InvalidOperationException("Enemy weapon root load ownership changed.");
            root = load.Read();
            return root != null;
        }
        private static void ValidateEntry(Entry e)
        {
            VerifyRoot(e.Root, e.Key);
            if (e.Data == null || e.Data.Pointer == IntPtr.Zero || e.Data.Guid.Value != e.Guid || e.Data.Path != e.Path ||
                e.Source == null || e.Source.AssetGuid.Value != e.SourceGuid || !Same(e.Source.PrefabRef, e.Prefab) ||
                e.Wrapper == null || e.Wrapper.AssetGuid.Value != e.Guid || !Same(e.Wrapper.PrefabRef, e.Prefab))
                throw new InvalidOperationException("Enemy weapon configuration changed: " + e.Path);
        }
        private static void ValidateOwned(RuntimeAssetResolutionContext ctx, int count, List<Entry> expected, Owner owner)
        {
            var assets = ctx.m_assetByGuid;
            var wrappers = ctx.m_loadedWrappers;
            if (assets == null || wrappers == null)
                throw new InvalidOperationException("Enemy weapon resolver caches are unavailable.");
            var pool = owner.Entries.Count > 0 ? PoolingSystem.Active : null;
            if (owner.Context.Pointer != ctx.Pointer || owner.Assets != assets.Pointer || owner.Wrappers != wrappers.Pointer ||
                owner.ProfileCount != count || expected != null && owner.Entries.Count != expected.Count ||
                owner.Entries.Count > 0 && (pool == null || pool.Pointer != owner.Pool))
                throw new InvalidOperationException("Enemy weapon context/catalog/pool changed after registration.");
            var resolution = owner.Entries.Count > 0 ? ctx.Cast<IAssetResolutionContext>() : null;
            for (int i = 0; i < owner.Entries.Count; ++i)
            {
                var e = owner.Entries[i];
                if (expected != null)
                {
                    var p = expected[i];
                    if (e.Index != p.Index || e.Key != p.Key || e.Guid != p.Guid || e.Path != p.Path || e.SourceGuid != p.SourceGuid || e.Data.Pointer != p.Data.Pointer)
                        throw new InvalidOperationException("Enemy weapon canonical snapshot changed after registration.");
                }
                ValidateEntry(e);
                if (!ctx.TryFindWrapperImpl(new AssetGuid { Value = e.SourceGuid }, out var source, false) || source?.Pointer != e.Source.Pointer ||
                    !ReadRoot(ctx, pool, e.Prefab, out var root) || root.Pointer != e.Root.Pointer)
                    throw new InvalidOperationException("Enemy weapon source ownership was lost: " + e.Key);
                var guid = new AssetGuid { Value = e.Guid };
                if (!assets.TryGetValue(guid, out var data) || data?.Pointer != e.Data.Pointer ||
                    !wrappers.TryGetValue(guid, out var wrapper) || wrapper?.Pointer != e.Wrapper.Pointer)
                    throw new InvalidOperationException("Enemy weapon registration ownership was lost: " + e.Path);
                if (e.Wrapper.Get(resolution)?.Pointer != e.Data.Pointer || e.Wrapper.AssetObject?.Pointer != e.Data.Pointer)
                    throw new InvalidOperationException("Enemy weapon resolver identity changed: " + e.Path);
            }
        }
        private static void Rollback(RuntimeAssetResolutionContext ctx, List<Entry> entries, List<Exception> errors) =>
            ReleaseEntries(ctx, entries, errors, pruneReleased: false, stage: "rollback");

        private static void ReleaseEntries(RuntimeAssetResolutionContext ctx, List<Entry> entries, List<Exception> errors, bool pruneReleased, string stage)
        {
            for (int i = entries.Count - 1; i >= 0; --i)
            {
                var e = entries[i]; var guid = new AssetGuid { Value = e.Guid }; bool released = false; bool dataReleased = false;
                try
                {
                    if (!ctx.m_loadedWrappers.TryGetValue(guid, out var w)) released = true;
                    else if (e.Wrapper != null && w?.Pointer == e.Wrapper.Pointer)
                    {
                        if (!ctx.m_loadedWrappers.Remove(guid)) throw new InvalidOperationException("Cannot remove owned enemy weapon wrapper.");
                        released = true;
                    }
                    else throw new InvalidOperationException("Foreign enemy weapon wrapper retained during " + stage + ".");
                }
                catch (Exception error) { errors.Add(error); }
                try
                {
                    if (!ctx.m_assetByGuid.TryGetValue(guid, out var data)) dataReleased = true;
                    else if (e.Data != null && data?.Pointer == e.Data.Pointer)
                    {
                        if (!ctx.m_assetByGuid.Remove(guid)) throw new InvalidOperationException("Cannot remove owned enemy weapon data.");
                        dataReleased = true;
                    }
                    else throw new InvalidOperationException("Foreign enemy weapon data retained during " + stage + ".");
                }
                catch (Exception error) { errors.Add(error); }
                if (released && e.Wrapper != null)
                {
                    try { UnityEngine.Object.Destroy(e.Wrapper); e.Wrapper = null; }
                    catch (Exception error) { errors.Add(error); }
                }
                if (pruneReleased && released && dataReleased && e.Wrapper == null)
                    entries.RemoveAt(i);
            }
        }
    }
}
