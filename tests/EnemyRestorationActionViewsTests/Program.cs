using System;
using System.Linq;
using System.Reflection;
using CrucibleUnlock;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;

internal static class Program
{
    private static int checks;
    private static void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); ++checks; }
    private static void Throws(Action act, string name)
    {
        try { act(); }
        catch (InvalidOperationException) { ++checks; return; }
        catch (AggregateException) { ++checks; return; }
        throw new Exception("Expected failure: " + name);
    }

    private sealed class Fixture
    {
        public RuntimeAssetResolutionContext Ctx = new RuntimeAssetResolutionContext();
        public EnemyRestorationCatalog Catalog = EnemyRestorationCatalog.Load();
        public EnemyRestorationProfile StaffProfile;
        public ActionData[] Actions;

        public Fixture()
        {
            AssetBase.Resolve = g => Ctx.FindAsset(g);
            StaffProfile = Catalog.Profiles.Single(p => p.Key == "inquisitor_staff");
            var repairs = Catalog.Profiles.SelectMany(p => p.ActionRepairs.Select(r => (Profile: p, Repair: r))).ToArray();
            Actions = new ActionData[repairs.Length];
            for (int i = 0; i < repairs.Length; ++i)
            {
                var (p, r) = repairs[i];
                Actions[i] = new MeleeAttackData
                {
                    Guid = new AssetGuid { Value = r.ClonedActionGuid },
                    Path = p.Path("action/" + r.RepairIndex)
                };
            }
        }

        public bool Ensure() => EnemyRestorationActionViews.Ensure(Ctx, Catalog, Actions);
        public void Empty(string name) => Check(Ctx.m_assetByGuid.Count == 0 && Ctx.m_loadedWrappers.Count == 0 && Ctx.m_allAssets.Count == 0, name);
    }

    public static void Main()
    {
        // 1. Abstract ScriptableObject guard & happy path registration & idempotency
        Check(typeof(AssetBase).IsAbstract && typeof(CommonActionDataAsset).IsAbstract &&
            typeof(ActionDataAsset).IsAbstract && typeof(MeleeAttackDataBaseAsset).IsAbstract,
            "fake ActionDataAsset hierarchy mirrors real IL2CPP abstract flags");
        Check(ScriptableObject.CreateInstance<ActionDataAsset>() == null,
            "ScriptableObject.CreateInstance rejects abstract ActionDataAsset (mirrors Unity)");
        var f = new Fixture();
        int created = ActionData.Created;
        Check(f.Actions.Length == 5, "embedded catalog has five repaired staff spell actions");
        Check(f.Ensure(), "all five repaired actions register cleanly");
        Check(f.Ctx.m_assetByGuid.Count == 5 && f.Ctx.m_loadedWrappers.Count == 5 && f.Ctx.m_allAssets.Count == 0,
            "exact five action registrations in resolver maps only, never m_allAssets");
        for (int i = 0; i < f.Actions.Length; ++i)
        {
            var data = f.Actions[i];
            var wrapper = (ActionDataAsset)f.Ctx.m_loadedWrappers[data.Guid];
            Check(wrapper is MeleeAttackDataAsset, "staff spell wrapper is concrete MeleeAttackDataAsset: " + i);
            Check(wrapper != null && wrapper.AssetGuid.Value == data.Guid.Value && wrapper.name == data.Path && wrapper.hideFlags == HideFlags.DontSave,
                "wrapper metadata matches canonical action: " + i);
            Check(f.Ctx.FindAsset(data.Guid).Pointer == data.Pointer && wrapper.AssetObject.Pointer == data.Pointer,
                "both AssetCtx.FindAsset and wrapper.AssetObject return canonical ActionData pointer: " + i);
            Check(data.Writes == 2, "no mutations on canonical simulation ActionData: " + i);
        }
        Check(ActionData.Created == created, "bridge creates zero simulation ActionData objects");
        Check(f.Ensure(), "idempotent re-entry on same context succeeds");
        EnemyRestorationActionViews.StopWithoutUnityReads();
        Check(f.Ensure(), "StopWithoutUnityReads preserves context ownership so same-context Ensure stays idempotent");
        f.Actions = (ActionData[])f.Actions.Clone();
        Check(f.Ensure(), "cloned array with identical pointers accepted");
        Check(EnemyRestorationActionViews.Ensure(f.Ctx, f.Catalog, f.Actions, publishedSnapshot: true), "published action snapshot cached");
        int beforeHit = f.Actions[0].PathReads;
        Check(EnemyRestorationActionViews.Ensure(f.Ctx, f.Catalog, f.Actions, publishedSnapshot: true) &&
            f.Actions[0].PathReads == beforeHit + 1, "published action hit validates ownership without rebuilding the canonical table");
        var changedActions = (ActionData[])f.Actions.Clone();
        changedActions[0] = null;
        Throws(() => EnemyRestorationActionViews.Ensure(f.Ctx, f.Catalog, changedActions, publishedSnapshot: true), "changed action snapshot revalidated");
        f.Ctx.m_loadedWrappers.Remove(f.Actions[0].Guid);
        Throws(() => EnemyRestorationActionViews.Ensure(f.Ctx, f.Catalog, f.Actions, publishedSnapshot: true), "cached action still checks live ownership");

        // 1b. Concrete wrapper dispatch for RangedAttackData and AnimatedActionData
        var mixed = new Fixture();
        mixed.Actions[1] = new RangedAttackData { Guid = mixed.Actions[1].Guid, Path = mixed.Actions[1].Path };
        mixed.Actions[2] = new AnimatedActionData { Guid = mixed.Actions[2].Guid, Path = mixed.Actions[2].Path };
        Check(mixed.Ensure(), "mixed concrete ActionData subclasses register cleanly");
        Check(mixed.Ctx.m_loadedWrappers[mixed.Actions[0].Guid] is MeleeAttackDataAsset, "MeleeAttackData -> MeleeAttackDataAsset");
        Check(mixed.Ctx.m_loadedWrappers[mixed.Actions[1].Guid] is RangedAttackDataAsset, "RangedAttackData -> RangedAttackDataAsset");
        Check(mixed.Ctx.m_loadedWrappers[mixed.Actions[2].Guid] is AnimatedActionDataAsset, "AnimatedActionData -> AnimatedActionDataAsset");

        // 2. Failure & atomic rollback cases
        foreach (string failure in new[]
        {
            "null", "length", "missing", "unsupportedActionType", "guid", "path", "pointer", "duplicatePointer", "profileIndex", "repairIndex",
            "assetCollision", "wrapperCollision", "pendingCollision", "listGuid", "listPath",
            "dictionaryPostAdd", "wrapperPostAdd", "globalResolve"
        })
        {
            f = new Fixture();
            var guid = f.Actions[0].Guid;
            int destroyedBefore = UnityEngine.Object.Destroyed;
            switch (failure)
            {
                case "null": f.Actions = null; break;
                case "length": f.Actions = new ActionData[2]; break;
                case "missing": f.Actions[0] = null; break;
                case "unsupportedActionType":
                    f.Actions[2] = new UnsupportedActionData { Guid = f.Actions[2].Guid, Path = f.Actions[2].Path };
                    break;
                case "guid": f.Actions[0].Guid = new AssetGuid { Value = 9 }; break;
                case "path": f.Actions[0].Path = "foreign"; break;
                case "pointer": f.Actions[0].Pointer = IntPtr.Zero; break;
                case "duplicatePointer": f.Actions[1].Pointer = f.Actions[0].Pointer; break;
                case "profileIndex": f.StaffProfile.Index = 99; break;
                case "repairIndex": f.StaffProfile.ActionRepairs[0].RepairIndex = 99; break;
                case "assetCollision": f.Ctx.m_assetByGuid.Add(guid, new MeleeAttackData()); break;
                case "wrapperCollision": f.Ctx.m_loadedWrappers.Add(guid, new MeleeAttackDataAsset()); break;
                case "pendingCollision": f.Ctx.m_wrappersBeingLoaded.Add(guid, new object()); break;
                case "listGuid": f.Ctx.m_allAssets.Add(new MeleeAttackData { Guid = guid, Path = "foreign" }); break;
                case "listPath": f.Ctx.m_allAssets.Add(new MeleeAttackData { Guid = new AssetGuid { Value = 8 }, Path = f.Actions[0].Path }); break;
                case "dictionaryPostAdd": f.Ctx.m_assetByGuid.FailAfterAdd = 2; break;
                case "wrapperPostAdd": f.Ctx.m_loadedWrappers.FailAfterAdd = 2; break;
                case "globalResolve": AssetBase.Resolve = _ => null; break;
            }
            Throws(() => f.Ensure(), failure);
            if (failure == "assetCollision" || failure == "wrapperCollision" || failure == "listGuid" || failure == "listPath")
                Check(f.Ctx.m_assetByGuid.Count + f.Ctx.m_loadedWrappers.Count + f.Ctx.m_allAssets.Count == 1, "foreign item preserved: " + failure);
            else
                f.Empty("no partial registrations after rollback: " + failure);
            if (failure == "unsupportedActionType")
                Check(UnityEngine.Object.Destroyed >= destroyedBefore + 2, "unsupported type failure rolls back earlier created wrappers");
            if (failure == "dictionaryPostAdd" || failure == "wrapperPostAdd" || failure == "globalResolve")
                Check(UnityEngine.Object.Destroyed >= destroyedBefore + 5, "rollback destroys all created ActionDataAsset wrappers: " + failure);
        }

        // 3. Post-registration mutation detection
        foreach (string mutation in new[] { "canonical", "wrapperGuid", "globalResolve", "assets", "wrappers", "catalog" })
        {
            f = new Fixture();
            Check(f.Ensure(), "mutation fixture ready: " + mutation);
            var wrapper = (ActionDataAsset)f.Ctx.m_loadedWrappers[f.Actions[0].Guid];
            switch (mutation)
            {
                case "canonical": f.Actions[0] = new MeleeAttackData { Guid = f.Actions[0].Guid, Path = f.Actions[0].Path }; break;
                case "wrapperGuid": wrapper.AssetGuid = new AssetGuid { Value = 123 }; break;
                case "globalResolve": AssetBase.Resolve = _ => null; break;
                case "assets": f.Ctx.m_assetByGuid = new FakeDictionary<AssetGuid, AssetObject>(); break;
                case "wrappers": f.Ctx.m_loadedWrappers = new FakeDictionary<AssetGuid, AssetBase>(); break;
                case "catalog": f.Catalog.Profiles = f.Catalog.Profiles.Take(1).ToArray(); break;
            }
            Throws(() => f.Ensure(), "mutation detected: " + mutation);
        }

        // 3a. Multi-session re-entry & m_allAssets isolation
        f = new Fixture();
        var staticAction = new MeleeAttackData { Guid = new AssetGuid { Value = 77 }, Path = "static/action" };
        var staticWrap = new MeleeAttackDataAsset { AssetGuid = staticAction.Guid };
        f.Ctx.m_allAssets.Add(staticAction);
        f.Ctx.m_assetByGuid.Add(staticAction.Guid, staticAction);
        f.Ctx.m_loadedWrappers.Add(staticAction.Guid, staticWrap);
        f.Ctx.m_allAssets.FailAfterAdd = 1;
        Check(f.Ensure() && f.Ctx.m_allAssets.Count == 1, "action Ensure never writes to m_allAssets");
        f.Ctx.m_allAssets.RemoveAt(0);
        Check(f.Ensure(), "action ownership survives m_allAssets shifts/removals");
        int destroyedRetire = UnityEngine.Object.Destroyed;
        EnemyRestorationActionViews.RetireContext(f.Ctx);
        Check(UnityEngine.Object.Destroyed - destroyedRetire == 5, "RetireContext destroys all 5 Session 1 action wrappers");
        Check(f.Ctx.m_assetByGuid.Count == 1 && f.Ctx.m_assetByGuid[staticAction.Guid].Pointer == staticAction.Pointer &&
            f.Ctx.m_loadedWrappers.Count == 1 && f.Ctx.m_loadedWrappers[staticAction.Guid].Pointer == staticWrap.Pointer,
            "RetireContext preserves unrelated static action entries");
        var session2Actions = f.Actions.Select(a => (ActionData)new MeleeAttackData { Guid = a.Guid, Path = a.Path }).ToArray();
        Check(EnemyRestorationActionViews.Ensure(f.Ctx, f.Catalog, session2Actions, publishedSnapshot: true),
            "Session 2 binds fresh repaired actions on reused context after RetireContext");
        Check(f.Ctx.m_assetByGuid[session2Actions[0].Guid].Pointer == session2Actions[0].Pointer && f.Ctx.m_allAssets.Count == 0,
            "Session 2 action resolves new pointer and leaves m_allAssets empty");
        var foreignActionWrap = new MeleeAttackDataAsset { AssetGuid = session2Actions[0].Guid };
        f.Ctx.m_loadedWrappers[session2Actions[0].Guid] = foreignActionWrap;
        destroyedRetire = UnityEngine.Object.Destroyed;
        Throws(() => EnemyRestorationActionViews.RetireContext(f.Ctx), "RetireContext refuses to remove foreign action wrapper");
        Check(f.Ctx.m_loadedWrappers[session2Actions[0].Guid].Pointer == foreignActionWrap.Pointer &&
            UnityEngine.Object.Destroyed - destroyedRetire == 4,
            "RetireContext retains foreign action wrapper and destroys only the 4 still-owned wrappers");

        // 3b. T-143: a resource manager reset keeps only the incoming resolver's ownership record
        f = new Fixture();
        Check(f.Ensure(), "keep fixture: first resolver ready");
        var incoming = new RuntimeAssetResolutionContext();
        Check(EnemyRestorationActionViews.Ensure(incoming, f.Catalog, f.Actions), "keep fixture: incoming resolver ready");
        var owners = (System.Collections.IDictionary)typeof(EnemyRestorationActionViews)
            .GetField("Owners", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        Check(owners.Contains(f.Ctx.Pointer) && owners.Contains(incoming.Pointer), "both resolvers are owned before reset");
        EnemyRestorationActionViews.KeepContext(incoming.Pointer);
        Check(owners.Count == 1 && owners.Contains(incoming.Pointer), "T-143: reset drops retired resolvers' action ownership records");
        int wrappersBefore = ScriptableObject.Created;
        Check(EnemyRestorationActionViews.Ensure(incoming, f.Catalog, f.Actions) && ScriptableObject.Created == wrappersBefore &&
            incoming.m_allAssets.Count == 0, "T-143: kept resolver stays idempotent after reset");
        Check(f.Ctx.m_loadedWrappers.Count == 5 && f.Ctx.m_allAssets.Count == 0, "T-143: reset does not touch the retired resolver's native caches");

        // 4. ActionViewBridge hit, one-shot miss diagnostics, and teardown clear
        f = new Fixture();
        TrialRepairLog.Logs.Clear();
        EnemyRestorationActionViewBridge.StopWithoutUnityReads();
        var owner = new EntityView { EntityRef = new EntityRef { Raw = 999UL } };
        var repair0 = f.StaffProfile.ActionRepairs[0];
        var action0 = f.Actions[0];
        EnemyRestorationOwnerScope.ResolvedProfile = null;
        Check(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog) == null && TrialRepairLog.Logs.Count == 0,
            "unproven owner returns null without logging miss");
        EnemyRestorationOwnerScope.ResolvedProfile = f.Catalog.Profiles.First(p => p.Key != "inquisitor_staff");
        Check(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog) == null && TrialRepairLog.Logs.Count == 0,
            "non-owning profile returns null without logging miss");
        EnemyRestorationOwnerScope.ResolvedProfile = f.StaffProfile;
        Check(EnemyRestorationActionViewBridge.TryResolve(owner, new MeleeAttackData { Guid = new AssetGuid { Value = repair0.SourceActionGuid } }, f.Catalog) == null && TrialRepairLog.Logs.Count == 0,
            "positive static GUID ignored by bridge");
        Check(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog) == null,
            "missing source ActionView in m_actionViewMap returns null");
        Check(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog) == null,
            "repeated miss returns null");
        Check(TrialRepairLog.Logs.Count(l => l.Contains("ACTION VIEW BRIDGE MISS")) == 1,
            "miss diagnostic logged strictly once per (profile, clonedGuid)");
        var sourceView = new ActionView();
        owner.m_actionViewMap.Add(new AssetGuid { Value = repair0.SourceActionGuid }, sourceView);
        Check(ReferenceEquals(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog), sourceView),
            "present source ActionView resolves cleanly for cloned ActionData");
        Check(ReferenceEquals(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog), sourceView),
            "repeated bridge hit returns source view");
        Check(TrialRepairLog.Logs.Count(l => l.Contains("ACTION VIEW BRIDGED")) == 1,
            "bridge hit logged strictly once per (profile, clonedGuid)");
        EnemyRestorationActionViewBridge.StopWithoutUnityReads();
        Check(ReferenceEquals(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog), sourceView) &&
            TrialRepairLog.Logs.Count(l => l.Contains("ACTION VIEW BRIDGED")) == 2,
            "StopWithoutUnityReads resets logged bridge set for next world");
        owner.m_actionViewMap.Remove(new AssetGuid { Value = repair0.SourceActionGuid });
        Check(EnemyRestorationActionViewBridge.TryResolve(owner, action0, f.Catalog) == null &&
            TrialRepairLog.Logs.Count(l => l.Contains("ACTION VIEW BRIDGE MISS")) == 2,
            "StopWithoutUnityReads resets logged miss set for next world");

        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a =>
            a.GetName().Name.StartsWith("Il2Cpp", StringComparison.OrdinalIgnoreCase) ||
            a.GetName().Name.StartsWith("Unity", StringComparison.OrdinalIgnoreCase)),
            "no game/Unity/Il2Cpp assemblies loaded");
        Console.WriteLine($"EnemyRestorationActionViews + ActionViewBridge tests: {checks} checks passed; 0 failures; no game DLLs.");
    }
}
