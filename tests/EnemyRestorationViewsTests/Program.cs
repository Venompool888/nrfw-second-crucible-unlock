using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppMoon;
using Il2CppMoon.Playmode;
using Il2CppMoon.Pooling;
using Il2CppQuantum;
using Il2CppMoon.Forsaken;

// Compile the production orchestration against pure managed fakes. No game or
// Unity assembly is referenced, loaded or executed by this test executable.
internal static class Program
{
    private static int checks;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        ++checks;
    }
    private static void Throws(Action action, string name)
    {
        try { action(); } catch (InvalidOperationException) { ++checks; return; }
        catch (AggregateException) { ++checks; return; }
        throw new Exception("Expected failure: " + name);
    }
    private static EnemyRestorationCatalog Catalog() => new EnemyRestorationCatalog
    {
        Profiles = new[]
        {
            new EnemyRestorationProfile { Index = 0, Key = "a", ViewTemplateGuid = 501, PrefabName = "PrefabA", PrefabGuid = new EnemyRestorationPrefabGuid { Data1 = 10, Data2 = 11 } },
            new EnemyRestorationProfile { Index = 1, Key = "b", ViewTemplateGuid = 502, PrefabName = "PrefabB", PrefabGuid = new EnemyRestorationPrefabGuid { Data1 = 20, Data2 = 21 } }
        }
    };
    private static RuntimeAssetResolutionContext Context()
    {
        var ctx = new RuntimeAssetResolutionContext();
        AssetBase.Resolve = guid => ctx.m_assetByGuid.TryGetValue(guid, out var found) ? found : null;
        InitializeQuantumAssetDatabase.GeneratedLut = new WorldLUTAsset
        {
            PooledPrefabs = new[]
            {
                new RuntimePooledPrefab { PrefabGuid = new SerializableGuid { m_data1 = 10, m_data2 = 11 } },
                new RuntimePooledPrefab { PrefabGuid = new SerializableGuid { m_data1 = 20, m_data2 = 21 } }
            },
            DebugNames = new[] { "PrefabA", "PrefabB" }
        };
        SetupSources(ctx, Catalog());
        ctx.CanonicalViews = new EntityViewData[Catalog().Profiles.Length];
        for (int i = 0; i < ctx.CanonicalViews.Length; ++i)
        {
            var p = Catalog().Profiles[i];
            var data = new EntityViewData { Guid = new AssetGuid { Value = p.ViewGuid }, Path = p.Path("view") };
            ctx.CanonicalViews[i] = data;
            ctx.SimulationAssets.Add(p.ViewGuid, data);
            ctx.SimulationStorage.Add(p.ViewGuid, data);
        }
        return ctx;
    }
    private static void Empty(RuntimeAssetResolutionContext ctx, string label)
    {
        Check(ctx.m_assetByGuid.Count == 0 && ctx.m_loadedWrappers.Count == 0 && ctx.m_allAssets.Count == 0, label);
    }
    // Adapter inspects this own managed test assembly only. It lets the same
    // test expose the frozen R4 implementation's duplicate view identity.
    private static bool Ensure(RuntimeAssetResolutionContext ctx, EnemyRestorationCatalog catalog) =>
        Ensure(ctx, catalog, ctx.CanonicalViews);
    private static bool Ensure(RuntimeAssetResolutionContext ctx, EnemyRestorationCatalog catalog, EntityViewData[] canonical)
    {
        var types = new[] { typeof(RuntimeAssetResolutionContext), typeof(EnemyRestorationCatalog), typeof(EntityViewData[]) };
        var method = typeof(EnemyRestorationViews).GetMethod("Ensure", types);
        var args = new object[] { ctx, catalog, canonical };
        if (method == null)
        {
            method = typeof(EnemyRestorationViews).GetMethod("Ensure", new[] { types[0], types[1] });
            args = new object[] { ctx, catalog };
        }
        try { return (bool)method.Invoke(null, args); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
    }
    private static void CanonicalChecks()
    {
        var catalog = Catalog(); var ctx = Context();
        int created = EntityViewData.Created;
        var source = ctx.CanonicalViews;
        var writes = new[] { source[0].Writes, source[1].Writes };
        Check(Ensure(ctx, catalog), "canonical graph registration ready");
        foreach (var p in catalog.Profiles)
        {
            var guid = new AssetGuid { Value = p.ViewGuid };
            var data = source[p.Index];
            Check(ctx.m_assetByGuid[guid].Pointer == data.Pointer, "Unity resolver must use canonical simulation view identity");
            var wrapper = (EntityViewDataAsset)ctx.m_loadedWrappers[guid];
            Check(wrapper.Get(ctx).Pointer == data.Pointer && wrapper.AssetObject.Pointer == data.Pointer,
                "both wrapper lookups return canonical view");
            Check(ctx.SimulationAssets[p.ViewGuid].Pointer == data.Pointer && ctx.SimulationStorage[p.ViewGuid].Pointer == data.Pointer,
                "Unity and simulation dynamic asset/storage fixture share exact pointer");
            Check(data.Writes == writes[p.Index], "canonical GUID/path never assigned by Unity registration");
        }
        Check(EntityViewData.Created == created, "Unity view registration creates no EntityViewData");
        Check(Ensure(ctx, catalog, (EntityViewData[])source.Clone()), "repeat accepts new snapshot array with same canonical pointers");
        var foreign = new[] { new EntityViewData { Guid = source[0].Guid, Path = source[0].Path }, source[1] };
        Throws(() => Ensure(ctx, catalog, foreign), "repeat refuses same GUID/path replacement canonical pointer");
        Check(ctx.m_assetByGuid[source[0].Guid].Pointer == source[0].Pointer, "rejected replacement preserves owned canonical pointer");

        foreach (string invalid in new[] { "null", "length", "element", "guid", "path", "duplicate", "index" })
        {
            ctx = Context(); catalog = Catalog();
            var input = (EntityViewData[])ctx.CanonicalViews.Clone();
            switch (invalid)
            {
                case "null": input = null; break;
                case "length": input = new[] { input[0] }; break;
                case "element": input[1] = null; break;
                case "guid": input[1] = new EntityViewData { Guid = new AssetGuid { Value = 7 }, Path = input[1].Path }; break;
                case "path": input[1] = new EntityViewData { Guid = input[1].Guid, Path = "foreign/path" }; break;
                case "duplicate": input[1] = input[0]; break;
                case "index": catalog.Profiles[1].Index = 0; break;
            }
            int wrapperCount = UnityEngine.ScriptableObject.Created;
            var capturedContext = ctx; var capturedCatalog = catalog;
            Throws(() => Ensure(capturedContext, capturedCatalog, input), "canonical preflight rejects " + invalid);
            Empty(ctx, "canonical invalid input leaves all Unity caches empty: " + invalid);
            Check(UnityEngine.ScriptableObject.Created == wrapperCount, "canonical invalid input creates no wrapper: " + invalid);
        }
        catalog = Catalog(); ctx = Context();
        var existing = new EntityViewData { Guid = ctx.CanonicalViews[0].Guid, Path = ctx.CanonicalViews[0].Path };
        ctx.m_assetByGuid.Add(existing.Guid, existing);
        Throws(() => Ensure(ctx, catalog), "foreign cached same GUID/path cannot be adopted as canonical");
        Check(ctx.m_assetByGuid[existing.Guid].Pointer == existing.Pointer && ctx.m_loadedWrappers.Count == 0,
            "foreign matching shape retained without owned wrapper");

        // The release bootstrap has fourteen profiles (including generic brute_female).
        // Model all fourteen dynamic/frame storage identities cleanly.
        ctx = Context(); ctx.SimulationAssets.Clear(); ctx.SimulationStorage.Clear();
        catalog = new EnemyRestorationCatalog { Profiles = new EnemyRestorationProfile[14] };
        ctx.CanonicalViews = new EntityViewData[14];
        var prefabs = new RuntimePooledPrefab[14]; var names = new string[14];
        for (int i = 0; i < 14; ++i)
        {
            var p = new EnemyRestorationProfile { Index = i, IsGeneric = i == 13, Key = "profile" + i, ViewTemplateGuid = 501 + i, PrefabName = "Prefab" + i,
                PrefabGuid = new EnemyRestorationPrefabGuid { Data1 = (ulong)(100 + i), Data2 = (ulong)(200 + i) } };
            catalog.Profiles[i] = p;
            var data = new EntityViewData { Guid = new AssetGuid { Value = p.ViewGuid }, Path = p.Path("view") };
            ctx.CanonicalViews[i] = data;
            ctx.SimulationAssets.Add(p.ViewGuid, data); ctx.SimulationStorage.Add(p.ViewGuid, data);
            prefabs[i] = new RuntimePooledPrefab { PrefabGuid = new SerializableGuid { m_data1 = p.PrefabGuid.Data1, m_data2 = p.PrefabGuid.Data2 } };
            names[i] = p.PrefabName;
        }
        InitializeQuantumAssetDatabase.GeneratedLut = new WorldLUTAsset { PooledPrefabs = prefabs, DebugNames = names };
        SetupSources(ctx, catalog);
        created = EntityViewData.Created;
        Check(Ensure(ctx, catalog), "complete fourteen profile canonical graph ready");
        Check(ctx.m_assetByGuid.Count == 14 && ctx.m_loadedWrappers.Count == 14 && ctx.m_allAssets.Count == 0,
            "fourteen canonical views registered in resolver maps only, never in static m_allAssets");
        foreach (var p in catalog.Profiles)
        {
            var guid = new AssetGuid { Value = p.ViewGuid };
            var canonical = ctx.CanonicalViews[p.Index];
            var wrapper = (EntityViewDataAsset)ctx.m_loadedWrappers[guid];
            Check(ctx.m_assetByGuid[guid].Pointer == canonical.Pointer && wrapper.Get(ctx).Pointer == canonical.Pointer &&
                wrapper.AssetObject.Pointer == canonical.Pointer && ctx.SimulationAssets[p.ViewGuid].Pointer == canonical.Pointer &&
                ctx.SimulationStorage[p.ViewGuid].Pointer == canonical.Pointer && canonical.Writes == 2,
                "fourteen profile Unity/global/dynamic/frame storage identity and immutability: " + p.Index);
        }
        Check(EntityViewData.Created == created, "complete fourteen profile registration creates no data");
    }
    private const long OfficialLutGuid = 8265928748392077239L;
    private static WorldLUTAsset CacheOfficialLut(RuntimeAssetResolutionContext ctx)
    {
        var lut = InitializeQuantumAssetDatabase.GeneratedLut;
        lut.AssetGuid = new AssetGuid { Value = OfficialLutGuid };
        ctx.m_loadedWrappers.Add(lut.AssetGuid, lut);
        InitializeQuantumAssetDatabase.GeneratedLut = null;
        return lut;
    }
    private static void FallbackChecks()
    {
        var catalog = Catalog();
        var ctx = Context();
        var lut = CacheOfficialLut(ctx);
        var created = UnityEngine.ScriptableObject.Created;
        var destroyed = UnityEngine.Object.Destroyed;
        Check(Ensure(ctx, catalog), "cached official LUT restores readiness when GeneratedLut is null");
        Check(InitializeQuantumAssetDatabase.GeneratedLut == null, "fallback never writes GeneratedLut");
        Check(ctx.m_loadedWrappers[new AssetGuid { Value = OfficialLutGuid }].Pointer == lut.Pointer,
            "fallback preserves official LUT wrapper identity");
        Check(ctx.m_assetByGuid.Count == 2 && ctx.m_loadedWrappers.Count == 3 && ctx.m_allAssets.Count == 0,
            "fallback appends only enemy resolver maps alongside original LUT, leaving m_allAssets untouched");
        Check(UnityEngine.ScriptableObject.Created - created == 2 && UnityEngine.Object.Destroyed == destroyed,
            "fallback creates only two enemy wrappers and destroys no source");
        created = UnityEngine.ScriptableObject.Created;
        Check(Ensure(ctx, catalog) && UnityEngine.ScriptableObject.Created == created &&
            ctx.m_loadedWrappers.Count == 3 && ctx.m_allAssets.Count == 0, "fallback repeat has no additions");

        ctx = Context(); lut = CacheOfficialLut(ctx);
        ctx.m_loadedWrappers.Remove(new AssetGuid { Value = OfficialLutGuid });
        created = UnityEngine.ScriptableObject.Created;
        Check(!Ensure(ctx, catalog), "uncached official LUT remains waiting");
        Empty(ctx, "uncached official LUT creates no stores");
        Check(UnityEngine.ScriptableObject.Created == created, "uncached official LUT creates no wrappers");

        ctx = Context(); lut = CacheOfficialLut(ctx);
        var key = new AssetGuid { Value = OfficialLutGuid };
        var wrong = new EntityViewDataAsset { AssetGuid = key };
        ctx.m_loadedWrappers[key] = wrong;
        created = UnityEngine.ScriptableObject.Created;
        Throws(() => Ensure(ctx, catalog), "cached official LUT wrong CLR type rejected");
        Check(ctx.m_loadedWrappers.Count == 1 && ctx.m_loadedWrappers[key].Pointer == wrong.Pointer &&
            ctx.m_assetByGuid.Count == 0 && ctx.m_allAssets.Count == 0 && UnityEngine.ScriptableObject.Created == created,
            "wrong cached type causes zero writes");

        ctx = Context(); lut = CacheOfficialLut(ctx);
        lut.AssetGuid = new AssetGuid { Value = OfficialLutGuid + 1 };
        created = UnityEngine.ScriptableObject.Created;
        Throws(() => Ensure(ctx, catalog), "cached LUT mismatched own GUID rejected");
        Check(ctx.m_loadedWrappers.Count == 1 && ctx.m_loadedWrappers[key].Pointer == lut.Pointer &&
            ctx.m_assetByGuid.Count == 0 && ctx.m_allAssets.Count == 0 && UnityEngine.ScriptableObject.Created == created,
            "wrong cached GUID causes zero writes");

        ctx = Context(); lut = CacheOfficialLut(ctx);
        lut.DebugNames[0] = "ForeignPrefab";
        created = UnityEngine.ScriptableObject.Created;
        Throws(() => Ensure(ctx, catalog), "cached LUT still enforces exact GUID/name");
        Check(ctx.m_loadedWrappers.Count == 1 && ctx.m_loadedWrappers[key].Pointer == lut.Pointer &&
            ctx.m_assetByGuid.Count == 0 && ctx.m_allAssets.Count == 0 && UnityEngine.ScriptableObject.Created == created,
            "cached prefab mismatch preflight leaves source untouched");

        ctx = Context(); lut = CacheOfficialLut(ctx);
        ctx.m_loadedWrappers.ThrowAfterAdd = 1;
        destroyed = UnityEngine.Object.Destroyed;
        Throws(() => Ensure(ctx, catalog), "fallback post-insert failure rolls back enemy registration");
        Check(ctx.m_loadedWrappers.Count == 1 && ctx.m_loadedWrappers[key].Pointer == lut.Pointer &&
            ctx.m_assetByGuid.Count == 0 && ctx.m_allAssets.Count == 0 && UnityEngine.Object.Destroyed - destroyed == 2,
            "fallback rollback preserves LUT and destroys only own enemy wrappers");
        Check(Ensure(ctx, catalog), "fallback retry succeeds after clean rollback");

        ctx = Context();
        ctx.m_loadedWrappers.Add(key, new EntityViewDataAsset { AssetGuid = key });
        Check(Ensure(ctx, catalog), "ready GeneratedLut takes precedence over unrelated cached wrong type");

        ctx = Context();
        var goodCached = new WorldLUTAsset { AssetGuid = key,
            PooledPrefabs = InitializeQuantumAssetDatabase.GeneratedLut.PooledPrefabs,
            DebugNames = new[] { "PrefabA", "PrefabB" } };
        ctx.m_loadedWrappers.Add(key, goodCached);
        InitializeQuantumAssetDatabase.GeneratedLut.DebugNames[0] = "WrongPrimary";
        Throws(() => Ensure(ctx, catalog), "invalid present GeneratedLut is not masked by valid fallback");
        Check(ctx.m_loadedWrappers.Count == 1 && ctx.m_assetByGuid.Count == 0 && ctx.m_allAssets.Count == 0,
            "invalid primary LUT retains source caches");
    }
    private static void SetupSources(RuntimeAssetResolutionContext ctx, EnemyRestorationCatalog catalog)
    {
        PoolingSystem.Active = new PoolingSystem();
        ctx.Sources.Clear();
        var prefabs = new List<PoolingSystem.PrefabData>();
        foreach (var p in catalog.Profiles)
        {
            var component = p.IsGeneric ? (UnityEngine.Component)new GenericNpcEntityView() : new HumanoidEnemyView();
            var root = new UnityEngine.GameObject { Component = component };
            prefabs.Add(new PoolingSystem.PrefabData { RootInstance = root, DefaultComponent = component, LoadKey = p.PrefabName });
            var wrapper = new EntityViewDataAsset { AssetGuid = new AssetGuid { Value = p.ViewTemplateGuid },
                ViewPrefabRef = new PooledPrefabRef { Guid = new SerializableGuid { m_data1 = p.PrefabGuid.Data1, m_data2 = p.PrefabGuid.Data2 } },
                ViewConfigs = p.IsGeneric ? null : new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings>(1),
                ViewConfigsRef = new GuidRef<EntityViewSettingsViewData>() };
            if (p.IsGeneric) wrapper.ForceNullViewConfigsRef();
            ctx.Sources.Add(p.ViewTemplateGuid, wrapper);
        }
        PoolingSystem.Active.m_prefabs = prefabs.ToArray();
    }
    private static void RootChecks()
    {
        foreach (string kind in new[] { "weapon", "childonly", "questnpc" })
        {
            var ctx = Context(); var catalog = Catalog();
            var root = PoolingSystem.Active.m_prefabs[0].RootInstance;
            root.Component = kind == "questnpc" ? new EntityView() : new UnityEngine.Component();
            root.Child = new HumanoidEnemyView();
            Throws(() => Ensure(ctx, catalog), "missing legal HumanoidEnemyView root fails closed: " + kind);
            Empty(ctx, "invalid root never publishes Unity views: " + kind);
        }
        var ready = Context(); var cat = Catalog();
        var source = ready.Sources[cat.Profiles[0].ViewTemplateGuid];
        Check(Ensure(ready, cat), "legal native root publishes readiness");
        var own = (EntityViewDataAsset)ready.m_loadedWrappers[new AssetGuid { Value = cat.Profiles[0].ViewGuid }];
        Check(ReferenceEquals(own.ViewConfigs, source.ViewConfigs), "official costume settings retained unchanged");
        Check(own.ViewPrefabRef.Guid.m_data1 == source.ViewPrefabRef.Guid.m_data1, "official root copied without model surgery");
        PoolingSystem.Active.m_prefabs[0].RootInstance.Component = new UnityEngine.Component();
        Throws(() => Ensure(ready, cat), "repeat readiness checks real root component");
        var waiting = Context(); cat = Catalog();
        PoolingSystem.Active.m_prefabs[0].RootInstance = null;
        PoolingSystem.Active.Done = false;
        Check(!Ensure(waiting, cat), "unloaded native root remains waiting");
        Empty(waiting, "waiting root creates no dynamic stores");
        PoolingSystem.Active.Done = true;
        Check(Ensure(waiting, cat), "official asset load completes without spawning");
        Check(PoolingSystem.Active.Loads == 2, "one asynchronous source-root load per distinct pool root retained");
        var loads = (System.Collections.IDictionary)typeof(EnemyRestorationViews)
            .GetField("RootLoads", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Check(loads.Count > 2, "source root loads retained for multiple contexts before reset");
        typeof(EnemyRestorationViews).GetMethod("KeepContext", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, new object[] { waiting.Pointer });
        Check(loads.Count == 2, "T-108: reset drops only retired managed root load references");
        var owned = (System.Collections.IDictionary)typeof(EnemyRestorationViews)
            .GetField("Owned", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Check(owned.Count == 1 && owned.Contains(waiting.Pointer), "T-108: reset keeps the reused resolver's ownership record only");
        Check(ready.m_loadedWrappers.Count == 2, "T-108: reset does not touch retired resolver's native caches");
        Check(Ensure(waiting, cat), "T-108: reused resolver and caches still validate after reset");
        var wrong = Context(); cat = Catalog();
        wrong.Sources[501].ViewPrefabRef = new PooledPrefabRef { Guid = new SerializableGuid { m_data1 = 30 } };
        Throws(() => Ensure(wrong, cat), "template GUID root mismatch refused");
        Empty(wrong, "wrong source root never registered");
        var pending = Context(); cat = Catalog(); pending.Sources.Clear();
        Check(!Ensure(pending, cat), "official wrapper delayed remains waiting");
        Empty(pending, "delayed wrapper cannot open entrance");
        var missingPool = Context(); cat = Catalog(); PoolingSystem.Active = null;
        Check(!Ensure(missingPool, cat), "pool unavailable remains waiting");
        Empty(missingPool, "missing pool cannot open entrance");
        var failedLoad = Context(); cat = Catalog();
        PoolingSystem.Active.FailResult = true;
        Throws(() => Ensure(failedLoad, cat), "completed root asset load without result fails closed");
        Empty(failedLoad, "failed source asset load never publishes Unity views");
        var changedPool = Context(); cat = Catalog(); Check(Ensure(changedPool, cat), "pool ownership fixture ready");
        PoolingSystem.Active = new PoolingSystem();
        Throws(() => Ensure(changedPool, cat), "replacement pool cannot inherit previous readiness");
        var changedSettings = Context(); cat = Catalog(); Check(Ensure(changedSettings, cat), "settings fixture ready");
        changedSettings.Sources[501].ViewConfigs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings>(1);
        Throws(() => Ensure(changedSettings, cat), "source settings pointer replacement fails closed");
    }
    private static void CostumeChecks()
    {
        var pureCostume = new HumanoidCostumeSettings();
        var cosmetic = new CosmeticEquipmentSettings();

        // 1. Pure HumanoidCostumeSettings source reuses its configs and preserves Source prefab ref.
        var ctx = Context(); var catalog = Catalog();
        catalog.Profiles[0].CostumeSourceViewGuid = 601;
        var costumeConfigs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings>(1);
        costumeConfigs[0] = pureCostume;
        ctx.Sources.Add(601, new EntityViewDataAsset
        {
            AssetGuid = new AssetGuid { Value = 601 },
            ViewConfigs = costumeConfigs,
            ViewConfigsRef = new GuidRef<EntityViewSettingsViewData> { Id = 777 }
        });
        ctx.CanonicalViews[0] = new EntityViewData { Guid = new AssetGuid { Value = catalog.Profiles[0].ViewGuid }, Path = catalog.Profiles[0].Path("view") };
        Check(Ensure(ctx, catalog), "pure costume override publishes readiness");
        var owned = (EntityViewDataAsset)ctx.m_loadedWrappers[new AssetGuid { Value = catalog.Profiles[0].ViewGuid }];
        Check(ReferenceEquals(owned.ViewConfigs, costumeConfigs) && owned.ViewConfigsRef.Id == 777, "pure costume settings retained with ref");
        Check(owned.ViewPrefabRef.Guid.m_data1 == ctx.Sources[501].ViewPrefabRef.Guid.m_data1, "costume override retains native ViewPrefabRef");

        // Replacing CostumeSource.ViewConfigs after registration fails closed.
        ctx.Sources[601].ViewConfigs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings>(1);
        Throws(() => Ensure(ctx, catalog), "costume source ViewConfigs replacement fails closed");

        // 2. Mixed [HumanoidCostumeSettings, CosmeticEquipmentSettings] filters out cosmetics and clears ViewConfigsRef.
        ctx = Context(); catalog = Catalog();
        catalog.Profiles[0].CostumeSourceViewGuid = 602;
        var mixedConfigs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings>(2);
        mixedConfigs[0] = pureCostume;
        mixedConfigs[1] = cosmetic;
        ctx.Sources.Add(602, new EntityViewDataAsset
        {
            AssetGuid = new AssetGuid { Value = 602 },
            ViewConfigs = mixedConfigs,
            ViewConfigsRef = new GuidRef<EntityViewSettingsViewData> { Id = 888 }
        });
        Check(Ensure(ctx, catalog), "mixed costume source strips cosmetics cleanly");
        owned = (EntityViewDataAsset)ctx.m_loadedWrappers[new AssetGuid { Value = catalog.Profiles[0].ViewGuid }];
        Check(owned.ViewConfigs.Length == 1 && ReferenceEquals(owned.ViewConfigs[0], pureCostume) && owned.ViewConfigsRef.Id == 0,
            "mixed costume source keeps only HumanoidCostumeSettings and clears ViewConfigsRef");
        ctx.Sources.Remove(602);
        Throws(() => Ensure(ctx, catalog), "lost costume source wrapper fails closed");

        // 3. Costume source with zero HumanoidCostumeSettings fails closed cleanly.
        ctx = Context(); catalog = Catalog();
        catalog.Profiles[0].CostumeSourceViewGuid = 603;
        var noCostumeConfigs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings>(1);
        noCostumeConfigs[0] = cosmetic;
        ctx.Sources.Add(603, new EntityViewDataAsset
        {
            AssetGuid = new AssetGuid { Value = 603 },
            ViewConfigs = noCostumeConfigs
        });
        Throws(() => Ensure(ctx, catalog), "costume source without HumanoidCostumeSettings rejected");
        Empty(ctx, "costume validation failure leaves caches empty");

        // 4. Null source ViewConfigsRef (both unfiltered and mixed-filtered) never calls set_ViewConfigsRef(null).
        ctx = Context(); catalog = Catalog();
        ctx.Sources[501].ForceNullViewConfigsRef();
        Check(Ensure(ctx, catalog), "null source ViewConfigsRef skipped safely without NullReferenceException");

        // 5. Generic non-humanoid view validates GenericNpcEntityView root and allows null/empty ViewConfigs.
        ctx = Context(); catalog = Catalog();
        catalog.Profiles[1].IsGeneric = true;
        SetupSources(ctx, catalog);
        PoolingSystem.Active.m_prefabs[1].RootInstance.Component = new GenericNpcEntityView();
        Check(Ensure(ctx, catalog), "generic profile accepts GenericNpcEntityView root and null ViewConfigs");
        Check(Ensure(ctx, catalog), "generic profile repeat validation remains idempotent");
        PoolingSystem.Active.m_prefabs[1].RootInstance.Component = new HumanoidEnemyView();
        Throws(() => Ensure(ctx, catalog), "generic profile rejects HumanoidEnemyView-only root");

        ctx = Context(); catalog = Catalog();
        catalog.Profiles[1].IsGeneric = true;
        SetupSources(ctx, catalog);
        ctx.Sources[502].ViewConfigs = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings>(0);
        PoolingSystem.Active.m_prefabs[1].RootInstance.Component = new GenericNpcEntityView();
        Check(Ensure(ctx, catalog), "generic profile also accepts empty ViewConfigs array");
    }
    private static void SharedListShiftAndRetireChecks()
    {
        var catalog = Catalog();
        var ctx = Context();
        var staticAsset = new EntityViewData { Guid = new AssetGuid { Value = 100 }, Path = "static/asset" };
        var staticWrapper = new EntityViewDataAsset { AssetGuid = staticAsset.Guid };
        ctx.m_allAssets.Add(staticAsset);
        ctx.m_assetByGuid.Add(staticAsset.Guid, staticAsset);
        ctx.m_loadedWrappers.Add(staticAsset.Guid, staticWrapper);
        ctx.m_allAssets.ThrowAfterAdd = 1; // Would fail if Ensure ever wrote to m_allAssets.
        Check(Ensure(ctx, catalog), "enemy views register without touching static m_allAssets");
        Check(ctx.m_allAssets.Count == 1 && ctx.m_allAssets[0].Pointer == staticAsset.Pointer,
            "dynamic enemy views never enter static m_allAssets enumeration");
        ctx.m_allAssets.RemoveAt(0);
        Check(Ensure(ctx, catalog), "enemy view ownership is immune to m_allAssets shifts/removals");
        ctx.m_allAssets.ThrowAfterAdd = 0;

        // Multi-session re-entry on the same RuntimeAssetResolutionContext: RetireContext
        // releases only our owned registrations and destroys only our wrappers, allowing
        // Session 2's fresh dynamic EntityViewData pointers (and even a replaced pool) to bind cleanly.
        var retire = typeof(EnemyRestorationViews).GetMethod("RetireContext", BindingFlags.Static | BindingFlags.NonPublic);
        Check(retire != null, "EnemyRestorationViews exposes RetireContext for session re-entry");
        int destroyedBefore = UnityEngine.Object.Destroyed;
        retire.Invoke(null, new object[] { ctx });
        Check(UnityEngine.Object.Destroyed - destroyedBefore == 2, "RetireContext destroys both Session 1 wrappers");
        Check(ctx.m_assetByGuid.Count == 1 && ctx.m_assetByGuid[staticAsset.Guid].Pointer == staticAsset.Pointer &&
            ctx.m_loadedWrappers.Count == 1 && ctx.m_loadedWrappers[staticAsset.Guid].Pointer == staticWrapper.Pointer,
            "RetireContext removes only owned enemy entries and preserves unrelated resolver entries");

        // Session 2: brand new dynamic EntityViewData pointers + fresh PoolingSystem on the same ctx.
        var session2 = new EntityViewData[catalog.Profiles.Length];
        for (int i = 0; i < session2.Length; ++i)
        {
            var p = catalog.Profiles[i];
            session2[i] = new EntityViewData { Guid = new AssetGuid { Value = p.ViewGuid }, Path = p.Path("view") };
        }
        SetupSources(ctx, catalog);
        Check(Ensure(ctx, catalog, session2), "Session 2 binds fresh dynamic views on reused context after RetireContext");
        for (int i = 0; i < session2.Length; ++i)
        {
            var guid = session2[i].Guid;
            Check(ctx.m_assetByGuid[guid].Pointer == session2[i].Pointer &&
                ctx.m_loadedWrappers[guid].AssetObject.Pointer == session2[i].Pointer,
                "Session 2 view lookup resolves new dynamic pointer: " + i);
        }
        Check(ctx.m_allAssets.Count == 0, "Session 2 also keeps m_allAssets completely empty");

        // Foreign entry safety during RetireContext: never removes or destroys a foreign wrapper.
        var foreignWrapper = new EntityViewDataAsset { AssetGuid = session2[0].Guid };
        ctx.m_loadedWrappers[session2[0].Guid] = foreignWrapper;
        destroyedBefore = UnityEngine.Object.Destroyed;
        Throws(() =>
        {
            try { retire.Invoke(null, new object[] { ctx }); }
            catch (TargetInvocationException e) when (e.InnerException != null)
            { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); }
        }, "RetireContext refuses to remove a foreign wrapper");
        Check(ctx.m_loadedWrappers[session2[0].Guid].Pointer == foreignWrapper.Pointer &&
            UnityEngine.Object.Destroyed - destroyedBefore == 1,
            "RetireContext preserves foreign wrapper and destroys only the still-owned wrapper");
    }
    // T-143: the runtime pump's cheap ready signature compares only the cache and pool
    // identities recorded at registration; entry ownership stays with the full Ensure.
    private static void SignatureChecks()
    {
        var method = typeof(EnemyRestorationViews).GetMethod("SignatureUnchanged", BindingFlags.Static | BindingFlags.NonPublic);
        Check(method != null, "T-143: views expose a cheap ready signature");
        if (method == null) return;
        bool Same(RuntimeAssetResolutionContext value) => (bool)method.Invoke(null, new object[] { value });
        var other = Context();
        var ctx = Context(); var catalog = Catalog();
        Check(!Same(ctx), "T-143: an unregistered resolver has no ready signature");
        Check(Ensure(ctx, catalog), "T-143: signature fixture ready");
        Check(Same(ctx), "T-143: registered resolver with unchanged caches and pool keeps its signature");
        Check(!Same(null) && !Same(other), "T-143: a missing or different resolver does not inherit the signature");
        var pool = PoolingSystem.Active;
        PoolingSystem.Active = new PoolingSystem();
        Check(!Same(ctx), "T-143: a replaced pool breaks the signature");
        PoolingSystem.Active = null;
        Check(!Same(ctx), "T-143: a missing pool breaks the signature");
        PoolingSystem.Active = pool;
        var assets = ctx.m_assetByGuid; ctx.m_assetByGuid = new FakeDictionary<AssetGuid, AssetObject>();
        Check(!Same(ctx), "T-143: a replaced asset cache breaks the signature");
        ctx.m_assetByGuid = assets;
        var wrappers = ctx.m_loadedWrappers; ctx.m_loadedWrappers = new FakeDictionary<AssetGuid, AssetBase>();
        Check(!Same(ctx), "T-143: a replaced wrapper cache breaks the signature");
        ctx.m_loadedWrappers = wrappers;
        var list = ctx.m_allAssets; ctx.m_allAssets = null;
        Check(Same(ctx) && Ensure(ctx, catalog), "m_allAssets is not owned, so null m_allAssets neither breaks signature nor validation");
        ctx.m_allAssets = list;
        Check(Same(ctx) && Ensure(ctx, catalog), "T-143: restored identities keep the signature and still validate");
        var guid = new AssetGuid { Value = catalog.Profiles[0].ViewGuid };
        var owned = ctx.m_assetByGuid[guid];
        ctx.m_assetByGuid.Remove(guid);
        Check(Same(ctx), "T-143: the signature reads no entries, so in-place entry loss waits for the full check");
        Throws(() => Ensure(ctx, catalog), "T-143: the full check still refuses in-place entry loss");
        ctx.m_assetByGuid.Add(guid, owned);
        typeof(EnemyRestorationViews).GetMethod("KeepContext", BindingFlags.Static | BindingFlags.NonPublic)?.Invoke(null, new object[] { other.Pointer });
        Check(!Same(ctx), "T-143: a retired resolver loses its signature with its ownership record");
    }
    private static void Main()
    {
        var catalog = Catalog();
        var ctx = Context();
        InitializeQuantumAssetDatabase.GeneratedLut = null;
        var created = UnityEngine.ScriptableObject.Created;
        Check(!Ensure(ctx, catalog), "LUT wait returns false");
        Empty(ctx, "LUT wait leaves caches empty");
        Check(UnityEngine.ScriptableObject.Created == created, "LUT wait creates no wrapper");
        RootChecks();
        CostumeChecks();
        CanonicalChecks();
        FallbackChecks();
        SharedListShiftAndRetireChecks();
        SignatureChecks();

        ctx = Context();
        Check(Ensure(ctx, catalog), "register ready");
        Check(ctx.m_assetByGuid.Count == 2 && ctx.m_loadedWrappers.Count == 2 && ctx.m_allAssets.Count == 0, "register resolver maps only, never static m_allAssets");
        created = UnityEngine.ScriptableObject.Created;
        Check(Ensure(ctx, catalog), "repeat is ready");
        Check(UnityEngine.ScriptableObject.Created == created && ctx.m_allAssets.Count == 0, "repeat creates/adds nothing");
        var first = ctx.m_loadedWrappers[new AssetGuid { Value = catalog.Profiles[0].ViewGuid }];
        var view = (EntityViewDataAsset)first;
        Check(view.ViewPrefabRef.Guid.m_data1 == 10 && view.ViewConfigs.Length == 1 && view.ViewConfigsRef.Id == 0, "exact native root and official settings");
        catalog.Profiles[0].PrefabName = "Changed";
        Throws(() => Ensure(ctx, catalog), "changed mutable catalog refused");
        Check(ctx.m_loadedWrappers[new AssetGuid { Value = Catalog().Profiles[0].ViewGuid }].Pointer == first.Pointer, "mutation failure preserves original registration");

        catalog = Catalog(); ctx = Context();
        var foreign = new EntityViewData { Guid = new AssetGuid { Value = catalog.Profiles[0].ViewGuid }, Path = "foreign" };
        ctx.m_assetByGuid.Add(foreign.Guid, foreign);
        created = UnityEngine.ScriptableObject.Created;
        Throws(() => Ensure(ctx, catalog), "foreign GUID refused");
        Check(ctx.m_assetByGuid[foreign.Guid].Pointer == foreign.Pointer && UnityEngine.ScriptableObject.Created == created, "foreign GUID retained/no wrapper created");

        ctx = Context();
        foreign = new EntityViewData { Guid = new AssetGuid { Value = 100 }, Path = catalog.Profiles[0].Path("view") };
        ctx.m_allAssets.Add(foreign);
        Throws(() => Ensure(ctx, catalog), "foreign list path refused");
        Check(ctx.m_allAssets.Count == 1 && ctx.m_allAssets[0].Pointer == foreign.Pointer, "foreign list retained");

        ctx = Context();
        ctx.m_wrappersBeingLoaded.Add(new AssetGuid { Value = catalog.Profiles[0].ViewGuid }, new object());
        Throws(() => Ensure(ctx, catalog), "pending async key refused");
        Empty(ctx, "pending failure leaves owned caches empty");

        ctx = Context();
        InitializeQuantumAssetDatabase.GeneratedLut.DebugNames[0] = "WrongName";
        Throws(() => Ensure(ctx, catalog), "GUID/name mismatch refused");
        Empty(ctx, "GUID/name failure untouched");

        ctx = Context();
        var destroyed = UnityEngine.Object.Destroyed;
        ctx.m_loadedWrappers.ThrowAfterAdd = 2;
        Throws(() => Ensure(ctx, catalog), "exception after dictionary insertion");
        Empty(ctx, "dictionary failure rolls back every owned key");
        Check(UnityEngine.Object.Destroyed - destroyed == 2, "dictionary failure destroys own wrappers");
        Check(Ensure(ctx, catalog), "retry after clean rollback succeeds");

        ctx = Context();
        foreign = new EntityViewData { Guid = new AssetGuid { Value = 105 }, Path = "original/source" };
        var foreignWrapper = new EntityViewDataAsset { AssetGuid = foreign.Guid };
        ctx.m_assetByGuid.Add(foreign.Guid, foreign);
        ctx.m_loadedWrappers.Add(foreign.Guid, foreignWrapper);
        ctx.m_allAssets.Add(foreign);
        ctx.m_loadedWrappers.ThrowAfterAdd = 2;
        Throws(() => Ensure(ctx, catalog), "rollback with unrelated original assets");
        Check(ctx.m_assetByGuid.Count == 1 && ctx.m_assetByGuid[foreign.Guid].Pointer == foreign.Pointer &&
            ctx.m_loadedWrappers.Count == 1 && ctx.m_loadedWrappers[foreign.Guid].Pointer == foreignWrapper.Pointer &&
            ctx.m_allAssets.Count == 1 && ctx.m_allAssets[0].Pointer == foreign.Pointer,
            "rollback retains all original cache/list pointers");

        ctx = Context();
        ctx.m_allAssets.ThrowAfterAdd = 1;
        Check(Ensure(ctx, catalog) && ctx.m_allAssets.Count == 0, "Ensure never writes to static m_allAssets");

        ctx = Context();
        AssetBase.Resolve = _ => null;
        Throws(() => Ensure(ctx, catalog), "global resolve mismatch fails closed");
        Empty(ctx, "lookup mismatch rollback");

        ctx = Context();
        Check(Ensure(ctx, catalog), "new context registers independently");
        ctx.m_loadedWrappers.Remove(new AssetGuid { Value = catalog.Profiles[0].ViewGuid });
        Throws(() => Ensure(ctx, catalog), "ownership lost refuses re-add");
        Check(ctx.m_loadedWrappers.Count == 1 && ctx.m_assetByGuid.Count == 2, "lost ownership failure does not mutate caches");
        Console.WriteLine("EnemyRestorationViews pure orchestration tests: " + checks + " passed.");
    }
}

public class FakeNative
{
    private static long next;
    public IntPtr Pointer { get; }
    public FakeNative()
    {
        Pointer = new IntPtr(System.Threading.Interlocked.Increment(ref next));
        Il2CppInterop.Runtime.IL2CPP.ByPointer[Pointer] = this;
    }
    public T TryCast<T>() where T : class => this as T;
}
public sealed class FakeDictionary<TKey, TValue> : FakeNative
{
    private readonly Dictionary<TKey, TValue> items = new Dictionary<TKey, TValue>();
    public int ThrowAfterAdd;
    public int Count => items.Count;
    public TValue this[TKey key] { get => items[key]; set => items[key] = value; }
    public bool ContainsKey(TKey key) => items.ContainsKey(key);
    public bool TryGetValue(TKey key, out TValue value) => items.TryGetValue(key, out value);
    public bool Remove(TKey key) => items.Remove(key);
    public void Add(TKey key, TValue value)
    {
        items.Add(key, value);
        if (ThrowAfterAdd > 0 && --ThrowAfterAdd == 0) throw new InvalidOperationException("Injected post-insert dictionary failure");
    }
}
public sealed class FakeList<T> : FakeNative
{
    private readonly List<T> items = new List<T>();
    public int ThrowAfterAdd;
    public int Count => items.Count;
    public int IndexReads;
    public T this[int index] { get { ++IndexReads; return items[index]; } set => items[index] = value; }
    public void RemoveAt(int index) => items.RemoveAt(index);
    public void Add(T value)
    {
        items.Add(value);
        if (ThrowAfterAdd > 0 && --ThrowAfterAdd == 0) throw new InvalidOperationException("Injected post-insert list failure");
    }
}
namespace Il2CppInterop.Runtime.InteropTypes.Arrays
{
    public class Il2CppReferenceArray<T> : FakeNative
    {
        private readonly T[] items;
        public int Length => items.Length;
        public T this[int index] { get => items[index]; set => items[index] = value; }
        public Il2CppReferenceArray(int length)
        {
            items = new T[length];
            Il2CppInterop.Runtime.IL2CPP.ArraySetters[Pointer] = (i, v) => items[i] = (T)v;
        }
    }
}
namespace UnityEngine
{
    public enum HideFlags { DontSave }
    public class Object : FakeNative
    {
        public string name;
        public HideFlags hideFlags;
        public static int Destroyed;
        public static void Destroy(Object value) { ++Destroyed; }
    }
    public class Component : Object { }
    public class GameObject : Object
    {
        public Component Component, Child;
        public Component GetComponent(System.Type type) => type.IsInstanceOfType(Component) ? Component : null;
    }
    public class ScriptableObject : Object
    {
        public static int Created;
        public static T CreateInstance<T>() where T : ScriptableObject, new() { ++Created; return new T(); }
    }
}
namespace Il2CppQuantum
{
    public struct AssetGuid { public long Value; }
    public class AssetObject : FakeNative
    {
        private AssetGuid guid; private string path; public int Writes;
        public AssetGuid Guid { get => guid; set { guid = value; ++Writes; } }
        public string Path { get => path; set { path = value; ++Writes; } }
    }
    public class EntityViewData : AssetObject { public static int Created; public EntityViewData() { ++Created; } }
    public interface IAssetResolutionContext { AssetObject FindAsset(AssetGuid guid); }
}
namespace Il2CppMoon { public struct SerializableGuid { public ulong m_data1, m_data2; } }
namespace Il2CppInterop.Runtime
{
    public static class Il2CppType { public static System.Type Of<T>() => typeof(T); }
    public static class IL2CPP
    {
        public static readonly Dictionary<IntPtr, object> ByPointer = new Dictionary<IntPtr, object>();
        public static readonly Dictionary<IntPtr, Action<int, object>> ArraySetters = new Dictionary<IntPtr, Action<int, object>>();
        public static IntPtr il2cpp_object_get_class(IntPtr obj) => obj;
        public static int il2cpp_array_element_size(IntPtr klass) => IntPtr.Size;
        public static void il2cpp_gc_wbarrier_set_field(IntPtr obj, IntPtr targetAddress, IntPtr value)
        {
            int index = checked((int)((targetAddress.ToInt64() - obj.ToInt64() - 4L * IntPtr.Size) / IntPtr.Size));
            ArraySetters[obj](index, ByPointer[value]);
        }
    }
}
namespace Il2CppMoon.Forsaken
{
    public class EntityView : UnityEngine.Component { }
    public class HumanoidEnemyView : EntityView { }
    public class GenericNpcEntityView : EntityView { }
    public class HumanoidCostumeSettings : FakeNative, Il2Cpp.IEntityViewSettings { }
    public class CosmeticEquipmentSettings : FakeNative, Il2Cpp.IEntityViewSettings { }
}
namespace Il2CppMoon.Pooling
{
    public class PoolingSystem : FakeNative
    {
        public static PoolingSystem Active;
        public class PrefabData { public UnityEngine.GameObject RootInstance; public UnityEngine.Component DefaultComponent; public string LoadKey; }
        public class Op { private readonly UnityEngine.GameObject root; private readonly PoolingSystem pool; public Op(PoolingSystem p, UnityEngine.Component c) { pool = p; root = new UnityEngine.GameObject { Component = c ?? new HumanoidEnemyView() }; } public UnityEngine.GameObject Result => pool.FailResult ? null : root; }
        public PrefabData[] m_prefabs;
        public bool Done = true, FailResult; public int Loads;
        public bool TryResolvePrefab(PooledPrefabRef p, out int index) { index = p.Guid.m_data1 >= 100 ? (int)p.Guid.m_data1 - 100 : p.Guid.m_data1 == 10 ? 0 : 1; return index >= 0 && index < m_prefabs.Length; }
        public Op LoadOpCreate(string key) { ++Loads; var m = m_prefabs == null ? null : Array.Find(m_prefabs, x => x != null && x.LoadKey == key); return new Op(this, m?.RootInstance?.Component ?? m?.DefaultComponent); }
        public bool LoadOpDone(Op op) => Done;
    }
    public struct PooledPrefabRef { public SerializableGuid Guid; }
    public struct RuntimePooledPrefab { public SerializableGuid PrefabGuid; }
}
namespace Il2CppMoon.Playmode { public static class InitializeQuantumAssetDatabase { public static WorldLUTAsset GeneratedLut; } }
namespace Il2Cpp
{
    public class AssetBase : UnityEngine.ScriptableObject
    {
        public AssetGuid AssetGuid;
        public static Func<AssetGuid, AssetObject> Resolve;
        public AssetObject AssetObject => Resolve(AssetGuid);
    }
    public interface IEntityViewSettings
    {
        IntPtr Pointer { get; }
        T TryCast<T>() where T : class;
    }
    public class EntityViewSettingsViewData { }
    public class GuidRef<T> { public long Id; public SerializableGuid Namespace; }
    public class EntityViewDataAsset : AssetBase
    {
        public PooledPrefabRef ViewPrefabRef;
        public Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<IEntityViewSettings> ViewConfigs;
        private GuidRef<EntityViewSettingsViewData> _viewConfigsRef = new GuidRef<EntityViewSettingsViewData>();
        public GuidRef<EntityViewSettingsViewData> ViewConfigsRef
        {
            get => _viewConfigsRef;
            set => _viewConfigsRef = value ?? throw new NullReferenceException("IL2CPP set_ViewConfigsRef cannot accept null");
        }
        public void ForceNullViewConfigsRef() => _viewConfigsRef = null;
        public EntityViewData Get(IAssetResolutionContext ctx) => (EntityViewData)ctx.FindAsset(AssetGuid);
    }
    public class WorldLUTAsset : AssetBase
    {
        public RuntimePooledPrefab[] PooledPrefabs;
        public string[] DebugNames;
    }
    public class RuntimeAssetResolutionContext : FakeNative, IAssetResolutionContext
    {
        public FakeDictionary<AssetGuid, AssetObject> m_assetByGuid = new FakeDictionary<AssetGuid, AssetObject>();
        public FakeDictionary<AssetGuid, AssetBase> m_loadedWrappers = new FakeDictionary<AssetGuid, AssetBase>();
        public FakeDictionary<AssetGuid, object> m_wrappersBeingLoaded = new FakeDictionary<AssetGuid, object>();
        public FakeList<AssetObject> m_allAssets = new FakeList<AssetObject>();
        public Dictionary<long, EntityViewDataAsset> Sources = new();
        public bool TryFindWrapperImpl(AssetGuid guid, out AssetBase wrapper, bool triggerLoading)
        { Sources.TryGetValue(guid.Value, out var source); wrapper = source; return wrapper != null; }
        public EntityViewData[] CanonicalViews;
        public Dictionary<long, EntityViewData> SimulationAssets = new();
        public Dictionary<long, EntityViewData> SimulationStorage = new();
        public T Cast<T>() => (T)(object)this;
        public AssetObject FindAsset(AssetGuid guid) => m_assetByGuid.TryGetValue(guid, out var asset) ? asset : null;
    }
}
