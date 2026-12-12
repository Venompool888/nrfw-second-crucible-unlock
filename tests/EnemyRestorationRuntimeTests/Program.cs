using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;

static class Program
{
    static readonly List<string> Failures = new();
    static int checks, loaderUpdates, missingPumps;
    static void Check(bool condition, string why) { ++checks; if (!condition) Failures.Add(why); }
    // Drives the exact no-argument pump now authorized for ModMain.OnUpdate.
    // Reflection lets the frozen R3 source compile and fail by missing dispatch,
    // without synthesizing readiness or directly calling a legacy callback.
    static void LoaderUpdate()
    {
        ++loaderUpdates;
        var pump = typeof(EnemyRestorationRuntime).GetMethod("PumpCurrentViews", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static,
            null, Type.EmptyTypes, null);
        if (pump == null) { ++missingPumps; return; }
        Check(pump.ReturnType == typeof(void), "Exact PumpCurrentViews() void ABI");
        try { pump.Invoke(null, null); }
        catch (TargetInvocationException error) { Failures.Add("Pump threw: " + error.InnerException); }
    }
    static RuntimeAssetResolutionContext Context()
    { var ctx = new RuntimeAssetResolutionContext(); Use(ctx); return ctx; }
    static void Use(RuntimeAssetResolutionContext ctx)
    {
        Core.AssetCtx = ctx;
        Global.Resolve = guid => ctx != null && ctx.m_assetByGuid.TryGetValue(guid, out var asset) ? asset : null;
    }
    static bool Publish(Frame frame, bool requireStorage = false)
    {
        var publisher = typeof(EnemyRestorationRuntime).GetMethod("PublishSimulationViews", BindingFlags.Static | BindingFlags.NonPublic);
        if (publisher == null) return false;
        publisher.Invoke(null, new object[] { frame, requireStorage });
        return true;
    }
    static Frame Simulation()
    {
        var frame = new Frame();
        EnemyRestorationRuntime.EnsureSimulationAssets(frame);
        Core.ResourceManager = frame.Context.ResourceManager;
        return frame;
    }
    static bool RejectsPublication(Frame frame, bool storage = false)
    {
        try { Publish(frame, storage); return false; }
        catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { return true; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference PublishUnobservedManager()
    {
        var frame=new Frame();
        EnemyRestorationRuntime.EnsureSimulationAssets(frame);
        Publish(frame);
        return new WeakReference(frame.Context.ResourceManager);
    }
    // T-043 review: a Unity view failure (PumpCurrentViews) must stop only the view side.
    // The next game's simulation registration and view publication stay available, so a
    // view problem on one peer can never close the third trial or skip its storage entries.
    static void ViewFailureKeepsSimulation()
    {
        Check(TrialRepairLog.Messages.Any(m => m.Contains("VIEWS DISABLED") && m.Contains("presentation only")),
            "T-043: view failure is logged as presentation-only");
        var nextGame = new Frame();
        bool registered = true;
        try { EnemyRestorationRuntime.EnsureSimulationAssets(nextGame); }
        catch (InvalidOperationException) { registered = false; }
        Check(registered && nextGame.DynamicAssetDB.Assets.Count == 27,
            "T-043/T-077: after a view failure the next game's simulation registration still runs (module not disabled)");
        Check(!RejectsPublication(nextGame), "T-043: after a view failure simulation view publication still succeeds");
        Check(!EnemyRestorationRuntime.CurrentViewsReady, "T-043: view readiness stays false after a view failure");
    }

    // T-043 review: the real spawn lookup applies the readiness predicate
    // (TrialFrameReadinessPolicy.NpcAssetMismatch) under the OnInit-chosen options.
    // Unity view state is not an input (views are failed and not ready here).
    static void SpawnLookupUsesReadinessOptions(EnemyRestorationProfile[] profiles)
    {
        var p = profiles[3];
        NpcData Npc(string path, long host) => new NpcData
        {
            Guid = new() { Value = p.NpcGuid }, Path = path,
            EntityDataAssetRef = new() { Id = new() { Value = host } },
            ControllerDataAssetRef = new() { Id = new() { Value = p.ControllerGuid } }
        };
        var frame = new Frame();
        Check(!EnemyRestorationRuntime.TryGetNpc(frame, p.Key, TrialContentOptions.Strict, out _), "T-043: absent Frame NPC is not resolved");
        frame.DynamicAssetDB.Assets[p.NpcGuid] = Npc(p.Path("npc"), p.HostGuid);
        Check(EnemyRestorationRuntime.TryGetNpc(frame, p.Key, TrialContentOptions.Strict, out var npc) && npc.Id.Value == p.NpcGuid,
            "T-043: content-equal Frame NPC resolves by GUID under strict");
        Check(EnemyRestorationRuntime.TryGetNpc(frame, p.Key, TrialContentOptions.WithoutPath, out npc) && npc.Id.Value == p.NpcGuid,
            "T-043: content-equal Frame NPC resolves under without-path");
        frame.DynamicAssetDB.Assets[p.NpcGuid] = Npc(null, p.HostGuid);
        Check(!EnemyRestorationRuntime.TryGetNpc(frame, p.Key, TrialContentOptions.Strict, out _),
            "T-043: Path-less copy is rejected when the self-test kept Path (strict)");
        Check(EnemyRestorationRuntime.TryGetNpc(frame, p.Key, TrialContentOptions.WithoutPath, out npc) && npc.Id.Value == p.NpcGuid,
            "T-043: Path-less copy is accepted when the self-test dropped Path, matching readiness");
        frame.DynamicAssetDB.Assets[p.NpcGuid] = Npc(null, p.HostGuid + 1);
        Check(!EnemyRestorationRuntime.TryGetNpc(frame, p.Key, TrialContentOptions.WithoutPath, out _),
            "T-043: a different host is rejected even without Path");
        frame.DynamicAssetDB.Assets[p.NpcGuid] = new EntityViewData { Guid = new() { Value = p.NpcGuid }, Path = p.Path("npc") };
        Check(!EnemyRestorationRuntime.TryGetNpc(frame, p.Key, TrialContentOptions.WithoutPath, out _), "T-043: wrong asset type is rejected");
        Check(!EnemyRestorationRuntime.TryGetNpc(frame, "unknown_profile", TrialContentOptions.WithoutPath, out _), "T-043: unknown key is rejected");
    }
    // T-143: the legacy checks below expect a full revalidation on every update. They run
    // with a zero deep-check interval; ReadySignatureSkipsFullValidation covers the cached path.
    static void DeepCheckInterval(long milliseconds) =>
        typeof(EnemyRestorationRuntime).GetField("_viewDeepCheckIntervalMs", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, milliseconds);
    static (int Views, int Weapons, int Actions, int Keepers, int Reactions) EnsureCalls() =>
        (EnemyRestorationViews.Calls, EnemyRestorationWeaponViews.Calls, EnemyRestorationActionViews.Calls,
            EnemyRestorationKeeperWeaponViews.Calls, EnemyRestorationReactionViews.Calls);
    static void ReadySignatureSkipsFullValidation(RuntimeAssetResolutionContext ctx, EnemyRestorationProfile[] profiles)
    {
        var interval = typeof(EnemyRestorationRuntime).GetField("_viewDeepCheckIntervalMs", BindingFlags.Static | BindingFlags.NonPublic);
        var deadline = typeof(EnemyRestorationRuntime).GetField("_nextViewDeepCheckMs", BindingFlags.Static | BindingFlags.NonPublic);
        Check(interval != null && deadline != null, "T-143: runtime has a deep-check interval and deadline");
        if (interval == null || deadline == null) return;
        var manager = Core.ResourceManager;
        DeepCheckInterval(60_000);
        LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady, "T-143: full pass leaves the runtime ready and arms the signature");
        var before = EnsureCalls(); int pumps = EnemyRestorationFireVfx.PumpCalls, signatures = EnemyRestorationViews.SignatureChecks;
        for (int i = 0; i < 5; ++i) LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnsureCalls() == before,
            "T-143: unchanged ready signature skips character/weapon/action/keeper/reaction Ensure");
        Check(EnemyRestorationViews.SignatureChecks == signatures + 5, "T-143: signature path still compares cache/pool pointers every update");
        Check(EnemyRestorationFireVfx.PumpCalls == pumps + 5, "T-143: ready companions keep pumping on the signature path");
        Global.Resolve = guid => guid.Value == profiles[9].ViewGuid ? new AssetObject { Guid = guid } : ctx.m_assetByGuid.GetValueOrDefault(guid);
        LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnsureCalls() == before,
            "T-143: a global wrapper change outside the signature waits for the deep check");
        deadline.SetValue(null, 0L);
        LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == before.Views + 1,
            "T-143: a due deep check reruns full validation and withdraws readiness on the global mismatch");
        Use(ctx); LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == before.Views + 2,
            "T-143: an unready runtime always takes the full path and recovers");
        before = EnsureCalls();
        EnemyRestorationViews.SignatureStable = false; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == before.Views + 1 &&
            EnemyRestorationReactionViews.Calls == before.Reactions + 1, "T-143: a changed cache/pool signature forces the full path at once");
        EnemyRestorationViews.SignatureStable = true; LoaderUpdate();
        Check(EnemyRestorationViews.Calls == before.Views + 1, "T-143: the full pass re-arms the signature");
        var other = Context(); LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && ReferenceEquals(EnemyRestorationViews.LastContext, other) &&
            EnemyRestorationViews.Calls == before.Views + 2, "T-143: a new resolver is fully validated before it is ready");
        Use(ctx); LoaderUpdate();
        Check(ReferenceEquals(EnemyRestorationViews.LastContext, ctx) && EnemyRestorationViews.Calls == before.Views + 3,
            "T-143: returning to the earlier resolver is fully validated again");
        // A different manager's snapshot does not match this resolver's entries, so only a
        // full pass (never the cached signature) can notice it.
        var otherSimulation = Simulation(); Publish(otherSimulation); LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == before.Views + 4,
            "T-143: a resource manager change is fully validated instead of reusing the signature");
        Core.ResourceManager = manager; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == before.Views + 5,
            "T-143: switching the manager back is fully validated again");
        DeepCheckInterval(0);
        deadline.SetValue(null, 0L);
    }
    static int Main(string[] args)
    {
        string source = args.Length == 0 ? "src/CrucibleUnlock/EnemyRestorationRuntime.cs" : args[0];
        EnemyRestorationRuntime.Install("managed-fixture", attachSimulationHook: false);
        Check(BuildGuard.Checks == 1, "Actual Install invokes build guard");
        Check(EnemyRestorationActionHooks.Installs == 1, "R10: view hooks install within module owner transaction");
        Check(EnemyRestorationRuntime.Catalog.Profiles.Length == 14, "Actual embedded catalog has all fourteen profiles");
        Check(!TrialRepairLog.Hooks.Any(h => h.TargetType == typeof(RuntimeAssetResolutionContext) && h.Method == "Update"),
            "Install must not depend on the uncalled RuntimeAssetResolutionContext.Update hook");
        Check(TrialRepairLog.Hooks.Count(h => h.TargetType == typeof(Il2CppMoon.Playmode.InitializeQuantumAssetDatabase) && h.Method == "InitializeResourceManager") == 1,
            "Exact ResourceManager reset hook retained");
        DeepCheckInterval(0);

        Use(null); EnemyRestorationViews.LutReady = false;
        LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == 0, "No current context remains unavailable without Ensure");
        Core.AssetCtx = new IAssetWrapperResolver(); LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == 0, "Non-runtime resolver remains unavailable without Ensure");
        var first = Context(); LoaderUpdate();
        Check(EnemyRestorationViews.Calls == 0, "R5: Unity must wait for simulation-owned views before Ensure");
        Check(typeof(EnemyRestorationRuntime).GetMethod("PublishSimulationViews", BindingFlags.Static | BindingFlags.NonPublic) != null,
            "R5: simulation-owned snapshot publisher must exist");
        Check(first.m_assetByGuid.Count == 0, "Waiting for publication does not write Unity caches");
        var simulation = Simulation();
        LoaderUpdate(); Check(EnemyRestorationViews.Calls == 0, "Known manager without publication still cannot Ensure");
        Check(Publish(simulation), "Actual simulation snapshot can publish all ten views");
        LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == 1, "LUT wait visits actual pump and remains unavailable");
        Check(first.m_assetByGuid.Count == 0, "LUT wait does not invent views");
        EnemyRestorationViews.LutReady = true; EnemyRestorationWeaponViews.Ready = false; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationWeaponViews.Calls == 1,
            "R10: character views alone cannot open third route while private weapon wrappers wait");
        Check(first.m_assetByGuid.Count == 14, "Weapon wrapper wait preserves only the fourteen completed character views");
        EnemyRestorationWeaponViews.Ready = true; EnemyRestorationActionViews.Ready = false; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationActionViews.Calls == 1 && EnemyRestorationKeeperWeaponViews.Calls == 0,
            "T-077: route stays closed while repaired enemy action wrappers wait");
        Check(first.m_assetByGuid.Count == 22, "Repaired action wait preserves only the fourteen character and eight weapon views");
        EnemyRestorationActionViews.Ready = true; EnemyRestorationKeeperWeaponViews.Ready = false; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationKeeperWeaponViews.Calls == 1 && EnemyRestorationReactionViews.Calls == 0,
            "R10: private wrappers cannot open route before keeper true item root is available");
        EnemyRestorationKeeperWeaponViews.Ready = true; EnemyRestorationReactionViews.Ready = false; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationReactionViews.Calls == 1,
            "R10: route remains closed until sword parry source clip/timeline is available");
        EnemyRestorationReactionViews.Ready = true; EnemyRestorationFireVfx.Ready = false; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationFireVfx.EnsureCalls == 1 && EnemyRestorationFireVfx.PumpCalls == 0,
            "T-039: waiting optional room3 fire VFX does not block readiness or third trial entry");
        EnemyRestorationFireVfx.ThrowEnsure = true; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationFireVfx.ErrorReports == 1,
            "T-039: optional room3 fire VFX error is isolated and does not block readiness");
        EnemyRestorationFireVfx.ThrowEnsure = false; EnemyRestorationFireVfx.Ready = true; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationFireVfx.PumpCalls >= 1,
            "Ready pump activates room3 fire VFX once template loads");
        Check(first.m_assetByGuid.Count == 27 && first.m_loadedWrappers.Count == 27, "All fourteen character, eight private weapon, and five repaired action wrappers available before ready");
        Check(EnemyRestorationRuntime.CurrentViewsReady && !first.m_assetByGuid.ContainsKey(new AssetGuid { Value = 3343704259559081122L }),
            "Embedded keeper blink needs no entry in the published private view set");
        var publishedWeapons = EnemyRestorationWeaponViews.LastWeapons;
        Check(publishedWeapons != null && publishedWeapons.Length == 14 && EnemyRestorationRuntime.Catalog.Profiles.Select((p,i) =>
            !p.HasPrivateWeapon ? publishedWeapons[i] == null : ReferenceEquals(publishedWeapons[i],simulation.DynamicAssetDB.Assets[p.PrivateWeaponGuid])).All(v=>v),
            "R10/T-040: weapon publication uses exact eight simulation clones; six unmodified/generic profiles are absent");
        var allRepairs = EnemyRestorationRuntime.Catalog.Profiles.SelectMany(p => p.ActionRepairs ?? Array.Empty<EnemyActionRepair>()).ToArray();
        var publishedActions = EnemyRestorationActionViews.LastActions;
        Check(publishedActions != null && publishedActions.Length == 5 && allRepairs.Length == 5 &&
            allRepairs.Select((r, i) => ReferenceEquals(publishedActions[i], simulation.DynamicAssetDB.Assets[r.ClonedActionGuid])).All(v => v),
            "T-077: repaired action publication uses exact five simulation ActionData clones");
        Check(EnemyRestorationViews.LastViews != null && EnemyRestorationViews.LastViews.Length == 14 &&
            EnemyRestorationViews.LastViews.Select((v,i) => ReferenceEquals(v,simulation.DynamicAssetDB.Assets[EnemyRestorationRuntime.Catalog.Profiles[i].ViewGuid])).All(v=>v),
            "Ensure receives the exact fourteen simulation objects rather than Unity-created duplicates");
        Check(Publish(simulation) && TrialRepairLog.Messages.Count(m=>m.Contains("SIMULATION VIEWS PUBLISHED")) == 1,
            "Same manager/same pointers republish is idempotent");
        var weakManager=PublishUnobservedManager(); GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Check(weakManager.IsAlive,"Published snapshot strongly retains manager even when no Frame/current Core reference remains");
        var snapshotType=typeof(EnemyRestorationRuntime).GetNestedType("SimulationViewSnapshot",BindingFlags.NonPublic);
        Check(snapshotType!=null&&!snapshotType.GetFields(BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).Any(f=>
            f.FieldType==typeof(Frame)||f.FieldType==typeof(InstanceDataStorage)),"Snapshot retains no Frame or storage");
        var collisionGuid = EnemyRestorationRuntime.Catalog.Profiles[9].ViewGuid;
        var retained = simulation.DynamicAssetDB.Assets[collisionGuid];
        simulation.DynamicAssetDB.Assets[collisionGuid] = new EntityViewData { Guid=retained.Guid, Path=retained.Path };
        Check(RejectsPublication(simulation), "Same manager cannot republish a different tenth view pointer");
        simulation.DynamicAssetDB.Assets[collisionGuid] = retained;
        var privateGuid = EnemyRestorationRuntime.Catalog.Profiles[1].PrivateWeaponGuid;
        var retainedWeapon = simulation.DynamicAssetDB.Assets[privateGuid];
        simulation.DynamicAssetDB.Assets[privateGuid] = new EnemyWeaponData { Guid=retainedWeapon.Guid,Path=retainedWeapon.Path };
        Check(RejectsPublication(simulation), "R10: same manager cannot republish different private weapon pointer");
        simulation.DynamicAssetDB.Assets[privateGuid] = retainedWeapon;
        var repairedActionGuid = allRepairs[0].ClonedActionGuid;
        var retainedAction = simulation.DynamicAssetDB.Assets[repairedActionGuid];
        simulation.DynamicAssetDB.Assets[repairedActionGuid] = new ActionData { Guid = retainedAction.Guid, Path = retainedAction.Path };
        Check(RejectsPublication(simulation), "T-077: same manager cannot republish different repaired action pointer");
        simulation.DynamicAssetDB.Assets[repairedActionGuid] = retainedAction;
        Check(TrialRepairLog.Messages.Count(m => m.Contains("VIEWS READY")) == 1, "One first-context ready record");
        int calls = EnemyRestorationViews.Calls; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == calls + 1, "Healthy same context remains ready and is strictly revalidated");

        var profiles = EnemyRestorationRuntime.Catalog.Profiles;
        Global.Resolve = guid => guid.Value == profiles[9].ViewGuid ? new AssetObject { Guid = guid } : first.m_assetByGuid.GetValueOrDefault(guid);
        LoaderUpdate(); Check(!EnemyRestorationRuntime.CurrentViewsReady, "Tenth global lookup pointer mismatch blocks complete readiness");
        Use(first); LoaderUpdate(); Check(EnemyRestorationRuntime.CurrentViewsReady, "Global mismatch is retryable");
        Global.Resolve = guid => guid.Value == privateGuid ? new EnemyWeaponData { Guid = guid } : first.m_assetByGuid.GetValueOrDefault(guid);
        LoaderUpdate(); Check(!EnemyRestorationRuntime.CurrentViewsReady, "R10: private weapon global lookup pointer mismatch blocks readiness");
        Use(first); LoaderUpdate(); Check(EnemyRestorationRuntime.CurrentViewsReady, "Private weapon global mismatch is retryable");
        Global.Resolve = guid => guid.Value == repairedActionGuid ? new ActionData { Guid = guid } : first.m_assetByGuid.GetValueOrDefault(guid);
        LoaderUpdate(); Check(!EnemyRestorationRuntime.CurrentViewsReady, "T-077: repaired action global lookup pointer mismatch blocks readiness");
        Use(first); LoaderUpdate(); Check(EnemyRestorationRuntime.CurrentViewsReady, "T-077: repaired action global mismatch is retryable");
        Global.Resolve = _ => throw new InvalidOperationException("New resolver not loaded");
        LoaderUpdate(); Check(!EnemyRestorationRuntime.CurrentViewsReady, "Global lookup exception blocks readiness without permanent disable");
        Use(first); LoaderUpdate(); Check(EnemyRestorationRuntime.CurrentViewsReady, "Global lookup exception retries on later loader update");

        var retired = new RuntimeAssetResolutionContext();
        var racedCurrent = Context();
        Core.ScriptedReads = new Queue<IAssetWrapperResolver>(new IAssetWrapperResolver[] { retired, racedCurrent });
        calls = EnemyRestorationViews.Calls; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == calls && retired.m_assetByGuid.Count == 0,
            "Resolver identity changes before Ensure: retired context receives no validation or writes");
        LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && ReferenceEquals(EnemyRestorationViews.LastContext, racedCurrent) && racedCurrent.m_assetByGuid.Count == 27,
            "Identity race does not permanently disable module; next update readies current resolver");

        TrialRepairLog.ResetResourceManager(); Check(!EnemyRestorationRuntime.CurrentViewsReady, "Actual reset hook clears readiness synchronously");
        Check(EnemyRestorationKeeperWeaponViews.Stops == 1 && EnemyRestorationReactionViews.Stops == 1 && EnemyRestorationActionViews.Stops == 1 && EnemyRestorationActionViewBridge.Stops == 1,
            "R10/T-077: resolver reset withdraws animation/action helpers without retaining retired context");
        Check(EnemyRestorationAudioDiagnostics.Stops == 1 && EnemyRestorationWeaponAudioRepair.Stops == 1 && EnemyRestorationFireVfx.Resets == 1,
            "T-108: resolver reset requests live VFX cleanup, not the shutdown-only managed clear");
        var snapshots = (System.Collections.IDictionary)typeof(EnemyRestorationRuntime)
            .GetField("ViewSnapshots", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Check(snapshots.Count == 1 && snapshots.Contains(simulation.Context.ResourceManager.Pointer),
            "T-108: reset drops retired snapshots but preserves an already published incoming snapshot");
        Check(EnemyRestorationWeaponViews.Keeps == 1 && EnemyRestorationActionViews.Keeps == 1 &&
            EnemyRestorationWeaponViews.LastKept == racedCurrent.Pointer && EnemyRestorationActionViews.LastKept == racedCurrent.Pointer,
            "T-143: reset keeps only the incoming resolver's weapon/action ownership, like character views");
        EnemyRestorationViews.LutReady = false;
        var second = Context(); LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && ReferenceEquals(EnemyRestorationViews.LastContext, second), "Resolver swap reads new Core.AssetCtx and waits for LUT");
        EnemyRestorationViews.LutReady = true; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady && second.m_assetByGuid.Count == 27, "Resolver swap becomes ready with fourteen character, eight weapon, and five repaired action wrappers");
        Check(TrialRepairLog.Messages.Count(m => m.Contains("VIEWS READY")) == 3, "One ready record for each first/raced/second successful context");
        Use(null); LoaderUpdate(); Check(!EnemyRestorationRuntime.CurrentViewsReady, "Loss of active context clears a prior ready flag");
        Use(second); LoaderUpdate(); Check(EnemyRestorationRuntime.CurrentViewsReady, "Current context restoration can retry");

        var nextSimulation = Simulation();
        var nextContext = Context();
        calls = EnemyRestorationViews.Calls; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls == calls,
            "New manager cannot borrow previously published manager snapshot");
        foreach (var profile in profiles)
        {
            var slot = nextSimulation.InstanceDataStorage.m_storageEntityViewData;
            slot.m_storage.Add((EntityViewData)nextSimulation.DynamicAssetDB.Assets[profile.ViewGuid]);
            slot.m_lookup.Add(profile.ViewGuid, slot.m_storage.Count);
        }
        var lastSlot = nextSimulation.InstanceDataStorage.m_storageEntityViewData;
        lastSlot.m_lookup[profiles[9].ViewGuid]=0;
        Check(RejectsPublication(nextSimulation,true),"Zero storage lookup index rejected before array access");
        lastSlot.m_lookup[profiles[9].ViewGuid]=lastSlot.m_storage.Count+1;
        Check(RejectsPublication(nextSimulation,true),"Out-of-range storage lookup index rejected before array access");
        lastSlot.m_lookup[profiles[9].ViewGuid]=10;
        var storageLast = lastSlot.m_storage[9]; lastSlot.m_storage[9] = new EntityViewData {Guid=storageLast.Guid,Path=storageLast.Path};
        Check(RejectsPublication(nextSimulation,true), "Tenth storage pointer mismatch prevents any snapshot publication");
        LoaderUpdate(); Check(EnemyRestorationViews.Calls == calls, "Failed storage publication remains waiting without Ensure");
        lastSlot.m_storage[9] = storageLast;
        Check(Publish(nextSimulation,true), "Complete exact storage pointers publish successfully");
        LoaderUpdate(); Check(EnemyRestorationRuntime.CurrentViewsReady, "New manager becomes ready after valid publication");
        var readyForFrame = typeof(EnemyRestorationRuntime).GetMethod("IsSimulationViewsReady",BindingFlags.Static|BindingFlags.NonPublic);
        Check(readyForFrame != null && (bool)readyForFrame.Invoke(null,new object[]{nextSimulation}) && !(bool)readyForFrame.Invoke(null,new object[]{simulation}),
            "Ready frame is scoped to current manager, preventing retired frame readiness");
        Core.ScriptedManagers = new Queue<FakeResourceManager>(new[] {nextSimulation.Context.ResourceManager,simulation.Context.ResourceManager});
        calls=EnemyRestorationViews.Calls; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady && EnemyRestorationViews.Calls==calls, "Manager identity race before Ensure performs no writes");
        Core.ResourceManager=nextSimulation.Context.ResourceManager; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady,"Manager identity race retries without disable");
        Core.ScriptedManagers=new Queue<FakeResourceManager>(new[]{nextSimulation.Context.ResourceManager,nextSimulation.Context.ResourceManager,simulation.Context.ResourceManager});
        LoaderUpdate(); Check(!EnemyRestorationRuntime.CurrentViewsReady,"Manager changed after Ensure cannot publish readiness");
        Core.ResourceManager=nextSimulation.Context.ResourceManager; LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady,"Final manager identity mismatch can retry");

        var missing=Simulation(); missing.DynamicAssetDB.Assets.Remove(profiles[9].ViewGuid);
        Check(RejectsPublication(missing),"Incomplete tenth simulation view rejected");
        var badPath=Simulation(); badPath.DynamicAssetDB.Assets[profiles[9].ViewGuid].Path="foreign";
        Check(RejectsPublication(badPath),"Wrong simulation view path rejected");
        var missingWeapon=Simulation(); missingWeapon.DynamicAssetDB.Assets.Remove(profiles[1].PrivateWeaponGuid);
        Check(RejectsPublication(missingWeapon), "R10: missing canonical private weapon prevents publication");
        var badWeaponPath=Simulation(); badWeaponPath.DynamicAssetDB.Assets[profiles[8].PrivateWeaponGuid].Path="foreign";
        Check(RejectsPublication(badWeaponPath), "R10: incorrect private weapon path rejected");
        var badWeaponType=Simulation(); badWeaponType.DynamicAssetDB.Assets[profiles[9].PrivateWeaponGuid]=new EntityViewData {Guid=new(){Value=profiles[9].PrivateWeaponGuid},Path=profiles[9].Path("weapon")};
        Check(RejectsPublication(badWeaponType), "R10: incorrect private weapon asset type rejected");
        var missingAction=Simulation(); missingAction.DynamicAssetDB.Assets.Remove(repairedActionGuid);
        Check(RejectsPublication(missingAction), "T-077: missing canonical repaired action prevents publication");
        var badActionPath=Simulation(); badActionPath.DynamicAssetDB.Assets[repairedActionGuid].Path="foreign";
        Check(RejectsPublication(badActionPath), "T-077: incorrect repaired action path rejected");
        var badActionType=Simulation(); badActionType.DynamicAssetDB.Assets[repairedActionGuid]=new EntityViewData {Guid=new(){Value=repairedActionGuid},Path=retainedAction.Path};
        Check(RejectsPublication(badActionType), "T-077: incorrect repaired action asset type rejected");
        // T-163: exit-to-main-menu -> re-enter world reuses the exact same ResourceManager
        // and RuntimeAssetResolutionContext without InitializeResourceManager running.
        static void SameResolverSessionReentry(EnemyRestorationProfile[] profiles, EnemyActionRepair[] allRepairs)
        {
            var reusedCtx = Context();
            var session1 = Simulation();
            var sharedManager = session1.Context.ResourceManager;
            foreach (var p in profiles)
            {
                var slot = session1.InstanceDataStorage.m_storageEntityViewData;
                slot.m_storage.Add((EntityViewData)session1.DynamicAssetDB.Assets[p.ViewGuid]);
                slot.m_lookup.Add(p.ViewGuid, slot.m_storage.Count);
            }
            DeepCheckInterval(60_000);
            Check(Publish(session1, requireStorage: true), "T-163: Session 1 publishes views cleanly");
            LoaderUpdate();
            Check(EnemyRestorationRuntime.CurrentViewsReady, "T-163: Session 1 views ready with signature armed");
            var session1View0 = session1.DynamicAssetDB.Assets[profiles[0].ViewGuid];
            var session1Weapon1 = session1.DynamicAssetDB.Assets[profiles[1].PrivateWeaponGuid];
            var session1Action0 = session1.DynamicAssetDB.Assets[allRepairs[0].ClonedActionGuid];
            Check(reusedCtx.m_assetByGuid[session1View0.Guid].Pointer == session1View0.Pointer &&
                reusedCtx.m_assetByGuid[session1Weapon1.Guid].Pointer == session1Weapon1.Pointer &&
                reusedCtx.m_assetByGuid[session1Action0.Guid].Pointer == session1Action0.Pointer,
                "T-163: Session 1 resolver bound Session 1 pointers");

            // Session 2 reuses sharedManager and reusedCtx (no InitializeResourceManager!).
            var session2 = new Frame();
            session2.Context.ResourceManager = sharedManager;
            EnemyRestorationRuntime.EnsureSimulationAssets(session2);
            foreach (var p in profiles)
            {
                var slot = session2.InstanceDataStorage.m_storageEntityViewData;
                slot.m_storage.Add((EntityViewData)session2.DynamicAssetDB.Assets[p.ViewGuid]);
                slot.m_lookup.Add(p.ViewGuid, slot.m_storage.Count);
            }
            // Partial overlap (mixed Session 1 + Session 2 pointers) must still be rejected.
            var session2View0 = session2.DynamicAssetDB.Assets[profiles[0].ViewGuid];
            session2.DynamicAssetDB.Assets[profiles[0].ViewGuid] = session1View0;
            Check(RejectsPublication(session2, storage: false), "T-163: partial overlap between Session 1 and Session 2 rejected");
            session2.DynamicAssetDB.Assets[profiles[0].ViewGuid] = session2View0;

            int retiresV = EnemyRestorationViews.Retires, retiresW = EnemyRestorationWeaponViews.Retires, retiresA = EnemyRestorationActionViews.Retires;
            int readyLogsBefore = TrialRepairLog.Messages.Count(m => m.Contains("VIEWS READY"));
            Check(Publish(session2, requireStorage: true), "T-163: Session 2 on same ResourceManager replaces published snapshot");
            LoaderUpdate();
            Check(EnemyRestorationRuntime.CurrentViewsReady, "T-163: Session 2 becomes ready immediately even when Session 1 signature interval had not elapsed");
            Check(EnemyRestorationViews.Retires == retiresV + 1 && EnemyRestorationWeaponViews.Retires == retiresW + 1 && EnemyRestorationActionViews.Retires == retiresA + 1,
                "T-163: Session 2 retired Session 1 view/weapon/action registrations on reused resolver");
            var session2Weapon1 = session2.DynamicAssetDB.Assets[profiles[1].PrivateWeaponGuid];
            var session2Action0 = session2.DynamicAssetDB.Assets[allRepairs[0].ClonedActionGuid];
            Check(reusedCtx.m_assetByGuid[session2View0.Guid].Pointer == session2View0.Pointer &&
                reusedCtx.m_assetByGuid[session2Weapon1.Guid].Pointer == session2Weapon1.Pointer &&
                reusedCtx.m_assetByGuid[session2Action0.Guid].Pointer == session2Action0.Pointer &&
                session2View0.Pointer != session1View0.Pointer,
                "T-163: reused resolver now points to Session 2 dynamic views, weapons, and actions");
            Check(TrialRepairLog.Messages.Count(m => m.Contains("VIEWS READY")) == readyLogsBefore + 1,
                "T-163: Session 2 logs a fresh VIEWS READY record");

            // Session 3 on the same ResourceManager and resolver also succeeds cleanly.
            var session3 = new Frame();
            session3.Context.ResourceManager = sharedManager;
            EnemyRestorationRuntime.EnsureSimulationAssets(session3);
            Check(Publish(session3, requireStorage: false), "T-163: Session 3 replaces Session 2 snapshot on same ResourceManager");
            LoaderUpdate();
            Check(EnemyRestorationRuntime.CurrentViewsReady &&
                reusedCtx.m_assetByGuid[new AssetGuid { Value = profiles[0].ViewGuid }].Pointer == session3.DynamicAssetDB.Assets[profiles[0].ViewGuid].Pointer,
                "T-163: Session 3 binds fresh pointers cleanly");
            DeepCheckInterval(0);
        }

        Core.ResourceManager=nextSimulation.Context.ResourceManager;
        Use(nextContext);
        ReadySignatureSkipsFullValidation(nextContext, profiles);
        Core.ResourceManager=nextSimulation.Context.ResourceManager;
        Use(nextContext);

        EnemyRestorationViews.ThrowEnsure = true; LoaderUpdate();
        Check(!EnemyRestorationRuntime.CurrentViewsReady, "Strict view validation failure disables readiness");
        EnemyRestorationViews.ThrowEnsure = false;
        int reads = FakeRuntime.Reads.Unity; FakeRuntime.Reads.Forbidden = true;
        LoaderUpdate(); Check(FakeRuntime.Reads.Unity == reads && !EnemyRestorationRuntime.CurrentViewsReady, "Disabled pump performs no Unity reads");
        FakeRuntime.Reads.Forbidden = false;
        ViewFailureKeepsSimulation();
        SpawnLookupUsesReadinessOptions(profiles);
        reads = FakeRuntime.Reads.Unity; FakeRuntime.Reads.Forbidden = true;
        LoaderUpdate(); Check(FakeRuntime.Reads.Unity == reads && !EnemyRestorationRuntime.CurrentViewsReady, "T-043: failed view pump stays stopped after simulation-side use");
        EnemyRestorationRuntime.StopWithoutUnityReads();
        LoaderUpdate(); Check(FakeRuntime.Reads.Unity == reads && !EnemyRestorationRuntime.CurrentViewsReady, "Explicit shutdown also performs no Unity reads");
        Check(EnemyRestorationKeeperWeaponViews.Stops == 2 && EnemyRestorationReactionViews.Stops == 2 && EnemyRestorationActionViews.Stops == 2 && EnemyRestorationActionViewBridge.Stops == 2,
            "R10/T-077: shutdown withdraws helper readiness without native teardown reads");
        Check(EnemyRestorationAudioDiagnostics.Stops == 2 && EnemyRestorationWeaponAudioRepair.Stops == 2 &&
            EnemyRestorationFireVfx.Stops == 2 && EnemyRestorationFireVfx.Resets == 1,
            "R13/T-038: shutdown clears audio/vfx helpers without native reads");
        FakeRuntime.Reads.Forbidden = false;

        EnemyRestorationRuntime.Install("managed-fixture", attachSimulationHook: false);
        // T-143 (M6): a failing live VFX cleanup must not escape the reset prefix or skip later stops.
        EnemyRestorationFireVfx.ThrowReset = true;
        int vfxStops = EnemyRestorationFireVfx.Stops, vfxErrors = EnemyRestorationFireVfx.ErrorReports, voiceStops = EnemyRestorationVoiceRepair.Stops;
        bool resetEscaped = false;
        try { TrialRepairLog.ResetResourceManager(); } catch (TargetInvocationException) { resetEscaped = true; }
        EnemyRestorationFireVfx.ThrowReset = false;
        Check(!resetEscaped, "T-143: reset prefix exceptions never reach the game's resource manager reset");
        Check(EnemyRestorationFireVfx.Stops == vfxStops + 1 && EnemyRestorationFireVfx.ErrorReports == vfxErrors + 1 &&
            EnemyRestorationVoiceRepair.Stops == voiceStops + 1,
            "T-143: failed VFX reset still drops managed VFX state, reports once and stops voice repair");
        var recovery = Simulation(); Context(); Publish(recovery); LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady, "T-108: a new manager recovers view readiness after a failure");
        EnemyRestorationViews.ThrowEnsure = true;
        for (int i = 0; i < 2; ++i)
        {
            LoaderUpdate();
            Check(!EnemyRestorationRuntime.CurrentViewsReady, "T-108: an attempt that fails remains unready");
            TrialRepairLog.ResetResourceManager();
            recovery = Simulation(); Context(); Publish(recovery);
        }
        EnemyRestorationViews.ThrowEnsure = false;
        calls = EnemyRestorationViews.Calls;
        LoaderUpdate();
        Check(EnemyRestorationViews.Calls == calls + 1 && EnemyRestorationRuntime.CurrentViewsReady,
            "T-143: each resource manager reset restores the view failure budget, so a later manager recovers");
        Check(TrialRepairLog.Messages.Count(m => m.Contains("VIEWS DISABLED")) == 3,
            "T-108: each failed view attempt is logged once");
        // Without a resource manager reset the T-108 process budget still holds across reinstall.
        EnemyRestorationViews.ThrowEnsure = true;
        for (int i = 0; i < 3; ++i)
        {
            LoaderUpdate();
            Check(!EnemyRestorationRuntime.CurrentViewsReady, "T-108: an attempt that fails remains unready");
            EnemyRestorationRuntime.StopWithoutUnityReads();
            EnemyRestorationRuntime.Install("managed-fixture", attachSimulationHook: false);
            recovery = Simulation(); Context(); Publish(recovery);
        }
        EnemyRestorationViews.ThrowEnsure = false;
        calls = EnemyRestorationViews.Calls;
        LoaderUpdate();
        Check(EnemyRestorationViews.Calls == calls && !EnemyRestorationRuntime.CurrentViewsReady,
            "T-108: three failed view attempts without a reset exhaust the process budget even across reinstall");
        Check(TrialRepairLog.Messages.Count(m => m.Contains("VIEWS DISABLED")) == 6,
            "T-108: view error logs are bounded by the budget");
        TrialRepairLog.ResetResourceManager();
        recovery = Simulation(); Context(); Publish(recovery); LoaderUpdate();
        Check(EnemyRestorationViews.Calls == calls + 1 && EnemyRestorationRuntime.CurrentViewsReady,
            "T-143: the next resource manager reset reopens views after an exhausted budget");
        reads = FakeRuntime.Reads.Unity;
        EnemyRestorationRuntime.StopWithoutUnityReads();
        FakeRuntime.Reads.Forbidden = true; LoaderUpdate();
        Check(FakeRuntime.Reads.Unity == reads && !EnemyRestorationRuntime.CurrentViewsReady,
            "Shutdown from enabled state performs no Unity reads");
        FakeRuntime.Reads.Forbidden = false;
        typeof(EnemyRestorationRuntime).GetField("_viewFailures", BindingFlags.Static | BindingFlags.NonPublic)?.SetValue(null, 0);
        EnemyRestorationRuntime.Install("managed-fixture", attachSimulationHook:true);
        var standalone=new Frame(); Core.ResourceManager=standalone.Context.ResourceManager;
        var standaloneContext=Context();
        typeof(EnemyRestorationRuntime).GetMethod("AfterSimulationInit",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{standalone});
        LoaderUpdate();
        Check(EnemyRestorationRuntime.CurrentViewsReady&&standaloneContext.m_assetByGuid.Count==27&&standalone.InstanceDataStorage.m_storageEntityViewData.m_storage.Count==0,
            "Actual standalone AfterSimulationInit publishes registered views without requiring third-trial storage");
        SameResolverSessionReentry(profiles, allRepairs);
        EnemyRestorationRuntime.StopWithoutUnityReads();
        Check(missingPumps == 0, "Actual runtime must expose the loader-driven PumpCurrentViews entry");
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name.StartsWith("Il2Cpp", StringComparison.OrdinalIgnoreCase) ||
            a.GetName().Name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)), "No game/Unity/Il2Cpp assemblies loaded");

        var report = new { source = Path.GetFullPath(source), actual_source_compiled = true, managed_fakes_only = true,
            checks, loader_updates = loaderUpdates, missing_pump_dispatches = missingPumps, ensure_calls = EnemyRestorationViews.Calls,
            ready_records = TrialRepairLog.Messages.Count(m => m.Contains("VIEWS READY")), passed = Failures.Count == 0, failures = Failures,
            limitation = "Exercises actual runtime Install/publication/pump with managed Core/View/Harmony fakes. Does not execute game DLLs, validate ModMain PE wiring, or establish live R5 readiness or native rendering." };
        if (args.Length > 1) File.WriteAllText(args[1], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        foreach (string failure in Failures) Console.WriteLine("FAIL: " + failure);
        Console.WriteLine($"EnemyRestorationRuntime actual-source managed tests: {checks} checks; {Failures.Count} failures; {missingPumps} missing pump dispatches; {EnemyRestorationViews.Calls} Ensure calls; no game DLLs.");
        return Failures.Count == 0 ? 0 : 1;
    }
}
