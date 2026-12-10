using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using Il2Cpp;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Initialization owns simulation writes. The loader's Unity main-thread
    // update pumps the current resolver. No cached Verified frame, and no spawns.
    internal static class EnemyRestorationRuntime
    {
        private static EnemyRestorationCatalog _catalog;
        private static volatile bool _enabled;
        private static IntPtr _lastReadyViewContext;
        private static int _reportedFailure;
        private static int _reportedViewWaitStates;
        private static volatile bool _currentViewsReady;
        // View side only (T-043): set by a Unity view failure, read only by the view pump.
        private static volatile bool _viewsFailed;
        // T-108 budget; T-143: cleared with _viewsFailed by the resource manager reset, so a
        // later world can recover instead of keeping views off until restart.
        private const int MaxViewFailures = 3;
        private static int _viewFailures;
        private static IntPtr _readyViewManager;
        // T-143: once ready, later pumps compare a cheap signature (resolver, manager, published
        // snapshot, and the view module's cache/pool pointers) and skip the full Ensure chain and
        // global wrapper loop while it is unchanged. The full path still runs at least once per
        // interval. Unity view side only; simulation never reads these fields.
        private static long _viewDeepCheckIntervalMs = 5000;
        private static long _nextViewDeepCheckMs;
        private static SimulationViewSnapshot _readySnapshot;
        // Unity view side only: tracks which (manager, snapshot) each resolver currently owns
        // so a new simulation session reusing the same ResourceManager and resolver can cleanly
        // retire Session 1's view wrappers and bind Session 2's dynamic pointers.
        private static readonly Dictionary<IntPtr, (IntPtr Manager, SimulationViewSnapshot Snapshot)> BoundViewContexts =
            new Dictionary<IntPtr, (IntPtr Manager, SimulationViewSnapshot Snapshot)>();
        private static readonly object ViewSnapshotGate = new object();
        private static readonly Dictionary<IntPtr, SimulationViewSnapshot> ViewSnapshots = new Dictionary<IntPtr, SimulationViewSnapshot>();
        private sealed class SimulationViewSnapshot
        {
            // Strong references prevent manager pointer reuse and keep the exact
            // simulation assets alive. No Frame or storage survives this callback.
            internal readonly object Manager;
            internal readonly EntityViewData[] Views;
            internal readonly IntPtr[] ViewPointers;
            internal readonly EnemyWeaponData[] Weapons;
            internal readonly IntPtr[] WeaponPointers;
            internal readonly ActionData[] Actions;
            internal readonly IntPtr[] ActionPointers;
            internal SimulationViewSnapshot(object manager, EntityViewData[] views, IntPtr[] pointers,
                EnemyWeaponData[] weapons, IntPtr[] weaponPointers, ActionData[] actions, IntPtr[] actionPointers)
            { Manager = manager; Views = views; ViewPointers = pointers; Weapons = weapons; WeaponPointers = weaponPointers; Actions = actions; ActionPointers = actionPointers; }
        }
        internal static bool CurrentViewsReady => _enabled && _currentViewsReady;
        internal static EnemyRestorationCatalog Catalog => _catalog;

        public static void Install(string modsDirectory, bool attachSimulationHook = true)
        {
            if (_enabled) return;
            BuildGuard.VerifyEnemyDatabase(modsDirectory);
            var catalog = EnemyRestorationCatalog.Load();
            var owner = new PatchOwner("NRFW.CrucibleUnlock.EnemyRestoration");
            try
            {
                if(attachSimulationHook)
                    TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) },
                        typeof(EnemyRestorationRuntime), postfix: nameof(AfterSimulationInit));
                TrialRepairLog.Patch(owner, typeof(Il2CppMoon.Playmode.InitializeQuantumAssetDatabase), "InitializeResourceManager",
                    new[] { typeof(Il2CppMoon.TheLoop.ViewFrame) }, typeof(EnemyRestorationRuntime),
                    prefix: nameof(BeforeResourceManagerReset), postfix: nameof(AfterResourceManagerReset));
                EnemyRestorationActionHooks.Install(owner);
                EnemyRestorationVoiceRepair.Install(owner);
                _catalog = catalog;
                _lastReadyViewContext = IntPtr.Zero;
                _reportedFailure = 0;
                _reportedViewWaitStates = 0;
                _currentViewsReady = false;
                _viewsFailed = false;
                _readyViewManager = IntPtr.Zero;
                _readySnapshot = null;
                BoundViewContexts.Clear();
                lock (ViewSnapshotGate) ViewSnapshots.Clear();
                _enabled = true;
                TrialRepairLog.Write("[enemy-restoration] installed; profiles=" + catalog.Profiles.Length +
                    "; build=" + catalog.SteamBuildId + "; QDB size matches; spawn wiring deferred");
            }
            catch
            {
                EnemyRestorationVoiceRepair.StopWithoutUnityReads();
                _enabled = false;
                _catalog = null;
                owner.UnpatchSelf();
                throw;
            }
        }

        internal static void EnsureSimulationAssets(Frame frame)
        {
            if(!_enabled || _catalog==null) throw new InvalidOperationException("Enemy module is unavailable.");
            EnemyRestorationRegistration.Register(_catalog,new EnemyRestorationNativeBackend(frame));
            EnemyRestorationActionRepair.Apply(frame);
            LogActionRepairSummary(_catalog);
        }

        private static void LogActionRepairSummary(EnemyRestorationCatalog catalog)
        {
            int repairedActions = 0, unmutedActions = 0;
            var spacingNotes = new StringBuilder();
            for (int i = 0; i < catalog.Profiles.Length; ++i)
            {
                var p = catalog.Profiles[i];
                if (p.ActionRepairs != null) repairedActions += p.ActionRepairs.Length;
                if (p.UnmutedActions != null) unmutedActions += p.UnmutedActions.Length;
                if (p.CombatSpacing != null)
                {
                    var s = p.CombatSpacing;
                    if (spacingNotes.Length > 0) spacingNotes.Append(',');
                    spacingNotes.Append(p.Key).Append("(slot=").Append(s.UnlockActionsFromSlot)
                        .Append(",strafe=").Append(s.StrafeDistanceMin.ToString(CultureInfo.InvariantCulture))
                        .Append('/').Append(s.StrafeDistanceOpt.ToString(CultureInfo.InvariantCulture))
                        .Append('/').Append(s.StrafeDistanceMax.ToString(CultureInfo.InvariantCulture))
                        .Append(",backAway=").Append(s.BackAwaySpeed.ToString(CultureInfo.InvariantCulture))
                        .Append(",chase=").Append(s.EnableChase ? "true" : "false").Append(')');
                }
            }
            if (repairedActions > 0 || unmutedActions > 0 || spacingNotes.Length > 0)
                TrialRepairLog.Write("[enemy-restoration] ACTION REPAIRS READY clonedActions=" + repairedActions +
                    "; unmutedActions=" + unmutedActions + "; spacing=" + (spacingNotes.Length > 0 ? spacingNotes.ToString() : "none") +
                    "; serializerRoundTrip=ok");
        }

        internal static void PublishSimulationViews(Frame frame, bool requireStorage = false)
        {
            if (!_enabled || _catalog == null || frame == null) throw new InvalidOperationException("Enemy module is unavailable.");
            var manager = frame.Context.ResourceManager;
            if (manager == null || manager.Pointer == IntPtr.Zero) throw new InvalidOperationException("Simulation resource manager is unavailable.");
            var views = new EntityViewData[_catalog.Profiles.Length];
            var viewPointers = new IntPtr[views.Length];
            // Only pruned weapons have private simulation assets. Their Unity
            // wrappers must resolve these exact objects, including the filtered
            // moveset; the seven untouched static weapons keep official wrappers.
            var weapons = new EnemyWeaponData[views.Length];
            var weaponPointers = new IntPtr[views.Length];
            var actionList = new List<ActionData>();
            var actionPointerList = new List<IntPtr>();
            int privateWeapons = 0;
            for (int i = 0; i < views.Length; i++)
            {
                var profile = _catalog.Profiles[i];
                var view = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = profile.ViewGuid })?.TryCast<EntityViewData>();
                if (view == null || view.Pointer == IntPtr.Zero || view.Guid.Value != profile.ViewGuid || view.Path != profile.Path("view"))
                    throw new InvalidOperationException("Simulation view mismatch: " + profile.Key);
                if (requireStorage)
                {
                    var slot = frame.InstanceDataStorage?.m_storageEntityViewData;
                    if (slot == null || !slot.m_lookup.TryGetValue(profile.ViewGuid, out int index) || index <= 0 ||
                        index > slot.m_storage.Count || slot.m_storage[index - 1]?.Pointer != view.Pointer)
                        throw new InvalidOperationException("Simulation view storage mismatch: " + profile.Key);
                }
                views[i] = view;
                viewPointers[i] = view.Pointer;
                if (profile.HasPrivateWeapon)
                {
                    var weapon = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = profile.PrivateWeaponGuid })?.TryCast<EnemyWeaponData>();
                    if (weapon == null || weapon.Pointer == IntPtr.Zero || weapon.Guid.Value != profile.PrivateWeaponGuid || weapon.Path != profile.Path("weapon"))
                        throw new InvalidOperationException("Simulation private weapon mismatch: " + profile.Key);
                    weapons[i] = weapon;
                    weaponPointers[i] = weapon.Pointer;
                    ++privateWeapons;
                }
                if (profile.ActionRepairs != null)
                {
                    for (int r = 0; r < profile.ActionRepairs.Length; r++)
                    {
                        var repair = profile.ActionRepairs[r];
                        string expectedPath = profile.Path("action/" + repair.RepairIndex);
                        var action = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = repair.ClonedActionGuid })?.TryCast<ActionData>();
                        if (action == null || action.Pointer == IntPtr.Zero || action.Guid.Value != repair.ClonedActionGuid || action.Path != expectedPath)
                            throw new InvalidOperationException("Simulation repaired action mismatch: " + expectedPath);
                        actionList.Add(action);
                        actionPointerList.Add(action.Pointer);
                    }
                }
            }
            var actions = actionList.ToArray();
            var actionPointers = actionPointerList.ToArray();
            var managerPointer = manager.Pointer;
            bool replaced = false;
            lock (ViewSnapshotGate)
            {
                if (!_enabled) throw new InvalidOperationException("Enemy module stopped during view publication.");
                if (ViewSnapshots.TryGetValue(managerPointer, out var existing))
                {
                    if (SnapshotMatches(existing, viewPointers, weaponPointers, actionPointers))
                        return;
                    // On exit-to-main-menu -> re-enter world, ResourceManager is reused across
                    // simulation sessions while DynamicAssetDB creates all new dynamic assets.
                    // Because `existing` strongly retains all previous dynamic assets, a fresh
                    // session produces 100% disjoint pointers; any partial overlap is still
                    // rejected as same-session corruption.
                    if (SnapshotDisjoint(existing, viewPointers, weaponPointers, actionPointers))
                    {
                        ViewSnapshots[managerPointer] = new SimulationViewSnapshot(manager, views, viewPointers, weapons, weaponPointers, actions, actionPointers);
                        replaced = true;
                    }
                    else
                    {
                        for (int i = 0; i < views.Length; i++)
                            if (existing.ViewPointers[i] != viewPointers[i])
                                throw new InvalidOperationException("Simulation view identity changed for the same resource manager.");
                            else if (existing.WeaponPointers[i] != weaponPointers[i])
                                throw new InvalidOperationException("Simulation private weapon identity changed for the same resource manager.");
                        if (existing.ActionPointers.Length != actionPointers.Length)
                            throw new InvalidOperationException("Simulation repaired action count changed for the same resource manager.");
                        for (int i = 0; i < actionPointers.Length; i++)
                            if (existing.ActionPointers[i] != actionPointers[i])
                                throw new InvalidOperationException("Simulation repaired action identity changed for the same resource manager.");
                        throw new InvalidOperationException("Simulation view identity changed for the same resource manager.");
                    }
                }
                else
                {
                    ViewSnapshots.Add(managerPointer, new SimulationViewSnapshot(manager, views, viewPointers, weapons, weaponPointers, actions, actionPointers));
                }
            }
            TrialRepairLog.Write("[enemy-restoration] SIMULATION VIEWS PUBLISHED profiles=" + views.Length +
                "; privateWeapons=" + privateWeapons + "; repairedActions=" + actions.Length + "; manager=" + managerPointer +
                "; storageChecked=" + requireStorage.ToString().ToLowerInvariant() + (replaced ? "; replaced=true" : ""));
        }

        private static bool SnapshotMatches(SimulationViewSnapshot existing, IntPtr[] viewPointers, IntPtr[] weaponPointers, IntPtr[] actionPointers)
        {
            if (existing.ViewPointers.Length != viewPointers.Length ||
                existing.WeaponPointers.Length != weaponPointers.Length ||
                existing.ActionPointers.Length != actionPointers.Length)
                return false;
            for (int i = 0; i < viewPointers.Length; i++)
                if (existing.ViewPointers[i] != viewPointers[i] || existing.WeaponPointers[i] != weaponPointers[i])
                    return false;
            for (int i = 0; i < actionPointers.Length; i++)
                if (existing.ActionPointers[i] != actionPointers[i])
                    return false;
            return true;
        }

        private static bool SnapshotDisjoint(SimulationViewSnapshot existing, IntPtr[] viewPointers, IntPtr[] weaponPointers, IntPtr[] actionPointers)
        {
            if (viewPointers.Length == 0 ||
                existing.ViewPointers.Length != viewPointers.Length ||
                existing.WeaponPointers.Length != weaponPointers.Length ||
                existing.ActionPointers.Length != actionPointers.Length)
                return false;
            for (int i = 0; i < viewPointers.Length; i++)
            {
                if (existing.ViewPointers[i] == viewPointers[i]) return false;
                if ((existing.WeaponPointers[i] == IntPtr.Zero) != (weaponPointers[i] == IntPtr.Zero)) return false;
                if (weaponPointers[i] != IntPtr.Zero && existing.WeaponPointers[i] == weaponPointers[i]) return false;
            }
            for (int i = 0; i < actionPointers.Length; i++)
                if (existing.ActionPointers[i] == actionPointers[i]) return false;
            return true;
        }

        internal static bool IsSimulationViewsReady(Frame frame) => CurrentViewsReady && frame != null &&
            frame.Context.ResourceManager?.Pointer == _readyViewManager;

        private static void BeforeResourceManagerReset()
        {
            // T-143 (M6): this prefix runs inside the game's own reset. Module cleanup,
            // including the Unity destroys in FireVfx.Reset, must never abort it.
            try
            {
                _currentViewsReady=false;
                _readyViewManager=IntPtr.Zero;
                _lastReadyViewContext=IntPtr.Zero;
                _readySnapshot = null;
                _viewsFailed = false;
                Interlocked.Exchange(ref _viewFailures, 0);
                EnemyRestorationWeaponViews.StopWithoutUnityReads();
                EnemyRestorationKeeperWeaponViews.StopWithoutUnityReads();
                EnemyRestorationReactionViews.StopWithoutUnityReads();
                EnemyRestorationActionViews.StopWithoutUnityReads();
                EnemyRestorationActionViewBridge.StopWithoutUnityReads();
                EnemyRestorationAudioDiagnostics.StopWithoutUnityReads();
                EnemyRestorationWeaponAudioRepair.StopWithoutUnityReads();
                try { EnemyRestorationFireVfx.Reset(); }
                catch (Exception vfxError)
                {
                    // Drop managed references even when a live clone could not be destroyed.
                    EnemyRestorationFireVfx.StopWithoutUnityReads();
                    EnemyRestorationFireVfx.ReportError(vfxError);
                }
                EnemyRestorationVoiceRepair.StopWithoutUnityReads();
            }
            catch (Exception error)
            {
                try { ReportViewWait(1024, "resource manager reset preparation: " + error.Message); }
                catch { }
            }
        }

        private static void AfterResourceManagerReset(Il2CppMoon.TheLoop.ViewFrame __0)
        {
            if (!_enabled) return;
            try
            {
                var ctx = __0?.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                var manager = ctx?.ResourceManager?.Pointer ?? IntPtr.Zero;
                if (manager == IntPtr.Zero) return;
                lock (ViewSnapshotGate)
                {
                    // The incoming simulation may already have published before the view reset.
                    ViewSnapshots.TryGetValue(manager, out var incoming);
                    ViewSnapshots.Clear();
                    if (incoming != null) ViewSnapshots.Add(manager, incoming);
                }
                EnemyRestorationViews.KeepContext(ctx.Pointer);
                // T-143: weapon/action ownership records and root loads of retired resolvers
                // are dropped the same way, instead of being retained until process exit.
                EnemyRestorationWeaponViews.KeepContext(ctx.Pointer);
                EnemyRestorationActionViews.KeepContext(ctx.Pointer);
                if (BoundViewContexts.TryGetValue(ctx.Pointer, out var keptBound))
                {
                    BoundViewContexts.Clear();
                    BoundViewContexts.Add(ctx.Pointer, keptBound);
                }
                else
                {
                    BoundViewContexts.Clear();
                }
            }
            catch (Exception error) { ReportViewWait(512, "resource manager reset cleanup: " + error.Message); }
        }

        private static void AfterSimulationInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            try
            {
                var assets = EnemyRestorationRegistration.Register(_catalog, new EnemyRestorationNativeBackend(__0));
                EnemyRestorationActionRepair.Apply(__0);
                PublishSimulationViews(__0);
                TrialRepairLog.Write("[enemy-restoration] SIMULATION READY profiles=" + _catalog.Profiles.Length +
                    "; assets=" + assets.Count + "; independent hosts/controllers/views/NPCs; no spawn changes");
            }
            catch (Exception error) { Fail("simulation initialization", error); }
        }

        internal static void PumpCurrentViews()
        {
            // Official UpdateAsyncQuantumViewAssetLoading.Tick inlines the
            // resolver Update body, so a detour on that body has no live caller.
            // Melon OnUpdate supplies retries without relying on native inlining.
            if (!_enabled || _viewsFailed || Volatile.Read(ref _viewFailures) >= MaxViewFailures) return;
            try
            {
                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var ctx = resolver?.TryCast<RuntimeAssetResolutionContext>();
                if (ctx == null)
                {
                    _currentViewsReady = false;
                    _lastReadyViewContext = IntPtr.Zero;
                    ReportViewWait(1, "current runtime resolver");
                    return;
                }
                if (_lastReadyViewContext != ctx.Pointer) _currentViewsReady = false;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;
                var managerPointer = manager?.Pointer ?? IntPtr.Zero;
                if (_readyViewManager != managerPointer) _currentViewsReady = false;
                SimulationViewSnapshot snapshot;
                lock (ViewSnapshotGate) ViewSnapshots.TryGetValue(managerPointer, out snapshot);
                if (snapshot == null)
                {
                    _currentViewsReady = false;
                    string publishedManagers;
                    lock (ViewSnapshotGate) publishedManagers = string.Join(",", ViewSnapshots.Keys);
                    ReportViewWait(16, "simulation views publication; current-manager=" + managerPointer + "; published-managers=" + publishedManagers);
                    return;
                }
                // Prove ownership before any writes or global wrapper lookups.
                // A retired resolver must not disable the current world's module.
                if (Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer ||
                    Il2CppMoon.Forsaken.Core.ResourceManager?.Pointer != managerPointer)
                {
                    _currentViewsReady = false;
                    ReportViewWait(2, "current resolver changed");
                    return;
                }
                // T-143: ready and nothing in the signature changed since the last full pass.
                if (_currentViewsReady && _lastReadyViewContext == ctx.Pointer && _readyViewManager == managerPointer &&
                    ReferenceEquals(_readySnapshot, snapshot) && Environment.TickCount64 < _nextViewDeepCheckMs &&
                    EnemyRestorationViews.SignatureUnchanged(ctx))
                {
                    PumpReadyViewCompanions(ctx);
                    return;
                }
                if (BoundViewContexts.TryGetValue(ctx.Pointer, out var bound) &&
                    bound.Manager == managerPointer && !ReferenceEquals(bound.Snapshot, snapshot))
                {
                    RetireBoundViews(ctx, managerPointer);
                }
                if (!EnemyRestorationViews.Ensure(ctx, _catalog, snapshot.Views))
                {
                    _currentViewsReady = false;
                    ReportViewWait(8, "official pooled prefab LUT");
                    return;
                }
                if (!BoundViewContexts.ContainsKey(ctx.Pointer))
                    BoundViewContexts.Add(ctx.Pointer, (managerPointer, snapshot));
                if (Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer ||
                    Il2CppMoon.Forsaken.Core.ResourceManager?.Pointer != managerPointer)
                {
                    _currentViewsReady = false;
                    ReportViewWait(2, "current resolver changed");
                    return;
                }
                if (EnemyRestorationWeaponViews.Ensure(ctx, _catalog, snapshot.Weapons, publishedSnapshot: true))
                {
                    if (!EnemyRestorationActionViews.Ensure(ctx, _catalog, snapshot.Actions, publishedSnapshot: true))
                    {
                        _currentViewsReady = false;
                        ReportViewWait(256, "repaired enemy action views");
                        return;
                    }
                    if (!EnemyRestorationKeeperWeaponViews.Ensure(ctx, _catalog))
                    {
                        _currentViewsReady = false;
                        ReportViewWait(64, "official keeper weapon template");
                        return;
                    }
                    if (!EnemyRestorationReactionViews.Ensure(ctx, _catalog))
                    {
                        _currentViewsReady = false;
                        ReportViewWait(128, "official sword parry reaction template");
                        return;
                    }
                    bool current=true;
                    try
                    {
                        int actionIndex = 0;
                        for (int i = 0; i < _catalog.Profiles.Length; i++)
                        {
                            var p = _catalog.Profiles[i];
                            var guid=new AssetGuid {Value=p.ViewGuid};
                            if(!ctx.m_assetByGuid.TryGetValue(guid,out var data) || data==null ||
                                !ctx.m_loadedWrappers.TryGetValue(guid,out var wrapper) || wrapper==null ||
                                data.Pointer != snapshot.ViewPointers[i] || wrapper.AssetObject?.Pointer!=data.Pointer) { current=false; break; }
                            if (p.HasPrivateWeapon)
                            {
                                var weaponGuid = new AssetGuid { Value = p.PrivateWeaponGuid };
                                if (!ctx.m_assetByGuid.TryGetValue(weaponGuid,out var weapon) || weapon == null ||
                                    !ctx.m_loadedWrappers.TryGetValue(weaponGuid,out var weaponWrapper) || weaponWrapper == null ||
                                    weapon.Pointer != snapshot.WeaponPointers[i] || weaponWrapper.AssetObject?.Pointer != weapon.Pointer) { current=false; break; }
                            }
                            if (p.ActionRepairs != null)
                            {
                                for (int r = 0; r < p.ActionRepairs.Length; r++)
                                {
                                    var actionGuid = new AssetGuid { Value = p.ActionRepairs[r].ClonedActionGuid };
                                    if (!ctx.m_assetByGuid.TryGetValue(actionGuid, out var action) || action == null ||
                                        !ctx.m_loadedWrappers.TryGetValue(actionGuid, out var actionWrapper) || actionWrapper == null ||
                                        actionIndex >= snapshot.ActionPointers.Length ||
                                        action.Pointer != snapshot.ActionPointers[actionIndex] ||
                                        actionWrapper.AssetObject?.Pointer != action.Pointer) { current = false; break; }
                                    ++actionIndex;
                                }
                                if (!current) break;
                            }
                        }
                        if (current && actionIndex != snapshot.ActionPointers.Length) current = false;
                    }
                    catch { current=false; }
                    current = current && Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer == ctx.Pointer &&
                        Il2CppMoon.Forsaken.Core.ResourceManager?.Pointer == managerPointer;
                    bool changedReadyManager = _readyViewManager != managerPointer;
                    if (current)
                    {
                        _readyViewManager = managerPointer;
                        _readySnapshot = snapshot;
                        _nextViewDeepCheckMs = Environment.TickCount64 + _viewDeepCheckIntervalMs;
                    }
                    _currentViewsReady=current;
                    if(!current) { ReportViewWait(4, "global wrapper resolution"); return; }
                    PumpReadyViewCompanions(ctx);
                    if(_lastReadyViewContext!=ctx.Pointer || changedReadyManager)
                    {
                        _lastReadyViewContext = ctx.Pointer;
                        TrialRepairLog.Write("[enemy-restoration] VIEWS READY profiles=" + _catalog.Profiles.Length +
                            "; repairedActions=" + snapshot.Actions.Length + "; manager=" + managerPointer +
                            "; character/private weapon/repaired action wrappers, keeper weapon and sword parry templates verified; official costume settings retained");
                    }
                }
                else
                {
                    _currentViewsReady = false;
                    ReportViewWait(32, "official private weapon views");
                }
            }
            catch (Exception error) { FailViews("Unity view resolution", error); }
        }

        // Unity main thread only: retire Session 1's view registrations on a reused
        // RuntimeAssetResolutionContext before binding Session 2's new dynamic pointers.
        private static void RetireBoundViews(RuntimeAssetResolutionContext ctx, IntPtr managerPointer)
        {
            _currentViewsReady = false;
            _readyViewManager = IntPtr.Zero;
            _readySnapshot = null;
            _lastReadyViewContext = IntPtr.Zero;
            EnemyRestorationActionViews.RetireContext(ctx);
            EnemyRestorationWeaponViews.RetireContext(ctx);
            EnemyRestorationViews.RetireContext(ctx);
            EnemyRestorationKeeperWeaponViews.StopWithoutUnityReads();
            EnemyRestorationReactionViews.StopWithoutUnityReads();
            EnemyRestorationActionViewBridge.StopWithoutUnityReads();
            EnemyRestorationAudioDiagnostics.StopWithoutUnityReads();
            EnemyRestorationWeaponAudioRepair.StopWithoutUnityReads();
            try { EnemyRestorationFireVfx.Reset(); }
            catch (Exception vfxError)
            {
                EnemyRestorationFireVfx.StopWithoutUnityReads();
                EnemyRestorationFireVfx.ReportError(vfxError);
            }
            EnemyRestorationVoiceRepair.StopWithoutUnityReads();
            BoundViewContexts.Remove(ctx.Pointer);
            TrialRepairLog.Write("[enemy-restoration] VIEWS RETIRED for new simulation snapshot; context=" +
                ctx.Pointer + "; manager=" + managerPointer);
        }

        // Per-frame work that follows a ready pump, on both the full and the signature path.
        private static void PumpReadyViewCompanions(RuntimeAssetResolutionContext ctx)
        {
            EnemyRestorationVoiceRepair.ResumeAfterViewPublication();
            try
            {
                if (EnemyRestorationFireVfx.Ensure(ctx))
                    EnemyRestorationFireVfx.Pump();
            }
            catch (Exception vfxError) { EnemyRestorationFireVfx.ReportError(vfxError); }
        }

        // T-043: a Unity view failure stops only the view pump and view repairs on this peer.
        // It never clears _enabled, which simulation-side registration (EnsureSimulationAssets
        // in the next game's OnInit) requires; otherwise this peer's later games would skip
        // registration or close the third trial while the other peers stay open.
        private static void FailViews(string stage, Exception error)
        {
            EnemyRestorationVoiceRepair.StopWithoutUnityReads();
            _viewsFailed = true;
            _currentViewsReady = false;
            _readyViewManager = IntPtr.Zero;
            _readySnapshot = null;
            int failures = Interlocked.Increment(ref _viewFailures);
            if (failures <= MaxViewFailures)
                TrialRepairLog.Write("[enemy-restoration] VIEWS DISABLED during " + stage +
                    " (presentation only; restored-enemy simulation registration stays enabled; failures=" + failures +
                    "/" + MaxViewFailures + "): " + error);
        }

        private static void ReportViewWait(int state, string reason)
        {
            if ((_reportedViewWaitStates & state) != 0) return;
            _reportedViewWaitStates |= state;
            TrialRepairLog.Write("[enemy-restoration] VIEWS WAIT: " + reason + "; main-thread retry active");
        }

        private static void Fail(string stage, Exception error)
        {
            EnemyRestorationVoiceRepair.StopWithoutUnityReads();
            _enabled = false;
            _currentViewsReady = false;
            _readyViewManager = IntPtr.Zero;
            _readySnapshot = null;
            if (Interlocked.Exchange(ref _reportedFailure, 1) == 0)
                TrialRepairLog.Write("[enemy-restoration] DISABLED during " + stage + ": " + error);
        }

        // Future spawn code must request the NPC from its current simulation
        // callback frame. This never constructs entities or retains a Frame.
        // T-043: Frame content only, through the same predicate as third-trial readiness
        // (TrialFrameReadinessPolicy.NpcAssetMismatch) under the options that this game's
        // OnInit self-test chose, so a Path dropped from readiness is dropped here too.
        // Unity view readiness and this module's view/enabled flags never decide a spawn.
        public static bool TryGetNpc(Frame frame, string key, TrialContentOptions options, out AssetRefNpcData npc)
        {
            npc = default;
            var catalog = _catalog;
            if (frame == null || key == null || catalog?.Profiles == null) return false;
            foreach (var profile in catalog.Profiles)
            {
                if (!string.Equals(profile.Key, key, StringComparison.Ordinal)) continue;
                var data = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = profile.NpcGuid })?.TryCast<NpcData>();
                var content = data == null ? null : new TrialNpcContent
                {
                    NpcPresent = true, NpcGuid = data.Guid.Value, NpcPath = data.Path,
                    Host = data.EntityDataAssetRef.Id.Value, Controller = data.ControllerDataAssetRef.Id.Value
                };
                var spec = new TrialNpcSpec
                {
                    Key = profile.Key, NpcGuid = profile.NpcGuid, NpcPath = profile.Path("npc"),
                    Host = profile.HostGuid, Controller = profile.ControllerGuid
                };
                if (TrialFrameReadinessPolicy.NpcAssetMismatch(content, spec, options) != null) return false;
                npc = new AssetRefNpcData { Id = new AssetGuid { Value = profile.NpcGuid } };
                return true;
            }
            return false;
        }

        public static void StopWithoutUnityReads()
        {
            _enabled = false;
            _currentViewsReady = false;
            _readyViewManager = IntPtr.Zero;
            _readySnapshot = null;
            BoundViewContexts.Clear();
            lock (ViewSnapshotGate) ViewSnapshots.Clear();
            EnemyRestorationViews.StopWithoutUnityReads();
            EnemyRestorationWeaponViews.StopWithoutUnityReads();
            EnemyRestorationKeeperWeaponViews.StopWithoutUnityReads();
            EnemyRestorationReactionViews.StopWithoutUnityReads();
            EnemyRestorationActionViews.StopWithoutUnityReads();
            EnemyRestorationActionViewBridge.StopWithoutUnityReads();
            EnemyRestorationAudioDiagnostics.StopWithoutUnityReads();
            EnemyRestorationWeaponAudioRepair.StopWithoutUnityReads();
            EnemyRestorationFireVfx.StopWithoutUnityReads();
            EnemyRestorationVoiceRepair.StopWithoutUnityReads();
            // Do not touch native objects or unpatch hooks during process teardown.
        }
    }
}
