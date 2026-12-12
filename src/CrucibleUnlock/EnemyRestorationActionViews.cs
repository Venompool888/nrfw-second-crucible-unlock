using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppQuantum;
using UnityEngine;

namespace CrucibleUnlock
{
    // Main-thread bridge for canonical cloned ActionData simulation assets.
    // Registers cloned dynamic ActionData instances and concrete ActionDataAsset
    // wrappers (e.g. MeleeAttackDataAsset; ActionDataAsset itself is abstract in
    // IL2CPP) in RuntimeAssetResolutionContext so EntityView.UpdateActionViewActionComponent
    // and EntityView.OnActionChanged resolve them without Addressables misses or error floods.
    internal static class EnemyRestorationActionViews
    {
        private sealed class Entry
        {
            public int RepairIndex;
            public string Key, Path;
            public long Guid, SourceGuid;
            public ActionData Data;
            public ActionDataAsset Wrapper;
        }

        private sealed class Owner
        {
            public RuntimeAssetResolutionContext Context;
            public IntPtr Assets, Wrappers;
            public int ProfileCount;
            public List<Entry> Entries;
        }

        private static readonly Dictionary<IntPtr, Owner> Owners = new Dictionary<IntPtr, Owner>();

        private sealed record Validated(IntPtr Context, EnemyRestorationCatalog Catalog, EnemyRestorationProfile[] Profiles, ActionData[] Actions);
        private static volatile Validated _validated;

        public static bool Ensure(RuntimeAssetResolutionContext ctx, EnemyRestorationCatalog catalog, ActionData[] canonicalActions,
            bool publishedSnapshot = false)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            if (catalog?.Profiles == null || catalog.Profiles.Length == 0 || canonicalActions == null)
                throw new InvalidOperationException("Canonical enemy repaired action snapshot is incomplete.");
            var pointer = ctx.Pointer;
            var generation = _validated;
            if (publishedSnapshot && generation != null && generation.Context == pointer && ReferenceEquals(generation.Catalog, catalog) &&
                ReferenceEquals(generation.Profiles, catalog.Profiles) && ReferenceEquals(generation.Actions, canonicalActions) &&
                Owners.TryGetValue(pointer, out var cached))
            {
                // The manager publishes immutable canonical arrays. Native cache contents can still change in place.
                ValidateOwned(ctx, catalog.Profiles.Length, null, cached);
                return true;
            }
            _validated = default;
            RequireCaches(ctx);
            int totalRepairs = 0;
            for (int i = 0; i < catalog.Profiles.Length; ++i)
            {
                var p = catalog.Profiles[i];
                if (p == null || p.Index != i || string.IsNullOrWhiteSpace(p.Key))
                    throw new InvalidOperationException("Enemy action profile identity mismatch at index " + i);
                if (p.ActionRepairs != null) totalRepairs += p.ActionRepairs.Length;
            }
            if (canonicalActions.Length != totalRepairs)
                throw new InvalidOperationException("Canonical enemy repaired action count mismatch.");
            var actions = (ActionData[])canonicalActions.Clone();
            var pointers = new HashSet<IntPtr>();
            var guids = new HashSet<long>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var expected = new List<Entry>(totalRepairs);
            int cursor = 0;
            for (int i = 0; i < catalog.Profiles.Length; ++i)
            {
                var p = catalog.Profiles[i];
                var repairs = p.ActionRepairs;
                if (repairs == null || repairs.Length == 0) continue;
                for (int r = 0; r < repairs.Length; ++r)
                {
                    var repair = repairs[r];
                    if (repair == null || repair.RepairIndex != cursor || repair.SourceActionGuid <= 0)
                        throw new InvalidOperationException("Enemy action repair identity mismatch: " + p.Key);
                    var data = actions[cursor];
                    string expectedPath = p.Path("action/" + repair.RepairIndex);
                    if (data == null || data.Pointer == IntPtr.Zero || data.Guid.Value != repair.ClonedActionGuid ||
                        data.Path != expectedPath || ((ulong)data.Guid.Value >> 62) != 3 ||
                        !pointers.Add(data.Pointer) || !guids.Add(data.Guid.Value) || !paths.Add(data.Path))
                        throw new InvalidOperationException("Canonical enemy repaired action identity mismatch: " + expectedPath);
                    expected.Add(new Entry
                    {
                        RepairIndex = repair.RepairIndex,
                        Key = p.Key,
                        Path = expectedPath,
                        Guid = repair.ClonedActionGuid,
                        SourceGuid = repair.SourceActionGuid,
                        Data = data
                    });
                    ++cursor;
                }
            }
            if (Owners.TryGetValue(ctx.Pointer, out var owner))
            {
                ValidateOwned(ctx, catalog.Profiles.Length, expected, owner);
                if (publishedSnapshot) _validated = new(pointer, catalog, catalog.Profiles, canonicalActions);
                return true;
            }
            for (int i = 0; i < expected.Count; ++i)
            {
                var entry = expected[i];
                var guid = new AssetGuid { Value = entry.Guid };
                if (ctx.m_assetByGuid.ContainsKey(guid) || ctx.m_loadedWrappers.ContainsKey(guid) ||
                    (ctx.m_wrappersBeingLoaded != null && ctx.m_wrappersBeingLoaded.ContainsKey(guid)))
                    throw new InvalidOperationException("Enemy repaired action GUID already registered: " + entry.Path);
            }
            if (ctx.m_allAssets != null)
            {
                for (int i = 0; i < ctx.m_allAssets.Count; ++i)
                {
                    var asset = ctx.m_allAssets[i];
                    if (asset != null && (guids.Contains(asset.Guid.Value) || paths.Contains(asset.Path)))
                        throw new InvalidOperationException("Enemy repaired action asset list collision: " + asset.Path);
                }
            }
            try
            {
                for (int i = 0; i < expected.Count; ++i)
                {
                    var entry = expected[i];
                    entry.Wrapper = CreateWrapper(entry.Data, entry.Path);
                    if (entry.Wrapper == null)
                        throw new InvalidOperationException("Cannot create enemy repaired action wrapper: " + entry.Path);
                    entry.Wrapper.name = entry.Path;
                    entry.Wrapper.hideFlags = HideFlags.DontSave;
                    entry.Wrapper.AssetGuid = new AssetGuid { Value = entry.Guid };
                    ValidateEntry(entry);
                }
                for (int i = 0; i < expected.Count; ++i)
                {
                    var entry = expected[i];
                    var guid = new AssetGuid { Value = entry.Guid };
                    // Never insert dynamic repaired actions into ctx.m_allAssets (static QDB enumeration).
                    ctx.m_assetByGuid.Add(guid, entry.Data);
                    ctx.m_loadedWrappers.Add(guid, entry.Wrapper);
                }
                owner = new Owner
                {
                    Context = ctx,
                    Assets = ctx.m_assetByGuid.Pointer,
                    Wrappers = ctx.m_loadedWrappers.Pointer,
                    ProfileCount = catalog.Profiles.Length,
                    Entries = expected
                };
                ValidateOwned(ctx, catalog.Profiles.Length, expected, owner);
                Owners.Add(pointer, owner);
                if (publishedSnapshot) _validated = new(pointer, catalog, catalog.Profiles, canonicalActions);
                return true;
            }
            catch (Exception error)
            {
                var errors = new List<Exception> { error };
                Rollback(ctx, expected, errors);
                if (errors.Count > 1)
                    throw new AggregateException("Enemy repaired action registration/rollback failed.", errors);
                throw;
            }
        }

        // Strong context ownership stays retained in Owners (matching EnemyRestorationViews
        // and EnemyRestorationWeaponViews) to prevent retired native pointer reuse and keep
        // repeated Ensure calls on the same resolver idempotent without native teardown reads.
        public static void StopWithoutUnityReads() => _validated = default;

        // T-143: called by the root module after a resource manager reset, like
        // EnemyRestorationViews.KeepContext. Only the reused resolver's record survives;
        // a dropped record can no longer alias a recycled pointer because it is gone.
        internal static void KeepContext(IntPtr context)
        {
            _validated = default;
            Owners.TryGetValue(context, out var current);
            Owners.Clear();
            if (current != null) Owners.Add(context, current);
        }

        // Unity main thread only: retire owned repaired-action registrations from a reused
        // resolver before binding a new simulation session's dynamic ActionData pointers.
        internal static void RetireContext(RuntimeAssetResolutionContext ctx)
        {
            _validated = default;
            if (ctx == null || !Owners.TryGetValue(ctx.Pointer, out var owner)) return;
            RequireCaches(ctx);
            var errors = new List<Exception>();
            ReleaseEntries(ctx, owner.Entries, errors, pruneReleased: true, stage: "retirement");
            if (owner.Entries.Count == 0) Owners.Remove(ctx.Pointer);
            if (errors.Count == 1) throw errors[0];
            if (errors.Count > 1) throw new AggregateException("Enemy repaired action view retirement failed.", errors);
        }

        private static ActionDataAsset CreateWrapper(ActionData data, string path)
        {
            // ActionDataAsset, CommonActionDataAsset, MeleeAttackDataBaseAsset, and
            // AnimatedActionDataBaseAsset are abstract in IL2CPP global-metadata.dat
            // (even though Il2CppInterop strips the abstract flag on managed proxies).
            // Unity's ScriptableObject.CreateInstance rejects abstract classes and returns null.
            if (data.TryCast<MeleeAttackData>() != null)
                return ScriptableObject.CreateInstance<MeleeAttackDataAsset>();
            if (data.TryCast<RangedAttackData>() != null)
                return ScriptableObject.CreateInstance<RangedAttackDataAsset>();
            if (data.TryCast<AnimatedActionData>() != null)
                return ScriptableObject.CreateInstance<AnimatedActionDataAsset>();
            throw new InvalidOperationException("Unsupported enemy repaired action type for concrete ActionDataAsset wrapper (" +
                data.GetType().Name + "): " + path);
        }

        private static void RequireCaches(RuntimeAssetResolutionContext ctx)
        {
            if (ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null)
                throw new InvalidOperationException("Enemy repaired action resolver caches are unavailable.");
        }

        private static void ValidateEntry(Entry e)
        {
            if (e.Data == null || e.Data.Pointer == IntPtr.Zero || e.Data.Guid.Value != e.Guid ||
                e.Data.Path != e.Path || e.Wrapper == null || e.Wrapper.AssetGuid.Value != e.Guid)
                throw new InvalidOperationException("Enemy repaired action configuration changed: " + e.Path);
        }

        private static void ValidateOwned(RuntimeAssetResolutionContext ctx, int count, List<Entry> expected, Owner owner)
        {
            var assets = ctx.m_assetByGuid;
            var wrappers = ctx.m_loadedWrappers;
            if (assets == null || wrappers == null)
                throw new InvalidOperationException("Enemy repaired action resolver caches are unavailable.");
            if (owner.Context.Pointer != ctx.Pointer || owner.Assets != assets.Pointer ||
                owner.Wrappers != wrappers.Pointer ||
                owner.ProfileCount != count || expected != null && owner.Entries.Count != expected.Count)
                throw new InvalidOperationException("Enemy repaired action context/catalog changed after registration.");
            for (int i = 0; i < owner.Entries.Count; ++i)
            {
                var e = owner.Entries[i];
                if (expected != null)
                {
                    var p = expected[i];
                    if (e.RepairIndex != p.RepairIndex || e.Key != p.Key || e.Guid != p.Guid ||
                        e.Path != p.Path || e.SourceGuid != p.SourceGuid || e.Data.Pointer != p.Data.Pointer)
                        throw new InvalidOperationException("Enemy repaired action canonical snapshot changed after registration.");
                }
                ValidateEntry(e);
                var guid = new AssetGuid { Value = e.Guid };
                if (!assets.TryGetValue(guid, out var data) || data?.Pointer != e.Data.Pointer ||
                    !wrappers.TryGetValue(guid, out var wrapper) || wrapper?.Pointer != e.Wrapper.Pointer)
                    throw new InvalidOperationException("Enemy repaired action registration ownership was lost: " + e.Path);
                if (e.Wrapper.AssetObject?.Pointer != e.Data.Pointer)
                    throw new InvalidOperationException("Enemy repaired action resolver identity changed: " + e.Path);
            }
        }

        private static void Rollback(RuntimeAssetResolutionContext ctx, List<Entry> entries, List<Exception> errors) =>
            ReleaseEntries(ctx, entries, errors, pruneReleased: false, stage: "rollback");

        private static void ReleaseEntries(RuntimeAssetResolutionContext ctx, List<Entry> entries, List<Exception> errors, bool pruneReleased, string stage)
        {
            for (int i = entries.Count - 1; i >= 0; --i)
            {
                var e = entries[i];
                var guid = new AssetGuid { Value = e.Guid };
                bool released = false;
                bool dataReleased = false;
                try
                {
                    if (!ctx.m_loadedWrappers.TryGetValue(guid, out var w)) released = true;
                    else if (e.Wrapper != null && w?.Pointer == e.Wrapper.Pointer)
                    {
                        if (!ctx.m_loadedWrappers.Remove(guid))
                            throw new InvalidOperationException("Cannot remove owned enemy repaired action wrapper.");
                        released = true;
                    }
                    else throw new InvalidOperationException("Foreign enemy repaired action wrapper retained during " + stage + ".");
                }
                catch (Exception error) { errors.Add(error); }
                try
                {
                    if (!ctx.m_assetByGuid.TryGetValue(guid, out var data)) dataReleased = true;
                    else if (e.Data != null && data?.Pointer == e.Data.Pointer)
                    {
                        if (!ctx.m_assetByGuid.Remove(guid))
                            throw new InvalidOperationException("Cannot remove owned enemy repaired action data.");
                        dataReleased = true;
                    }
                    else throw new InvalidOperationException("Foreign enemy repaired action data retained during " + stage + ".");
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
