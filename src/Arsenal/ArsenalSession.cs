using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppQuantum;

namespace Arsenal;

public sealed partial class ArsenalMod
{
    private sealed class ArsenalSession
    {
        internal IntPtr Storage;
        internal readonly HashSet<string> Completed = new();
        internal readonly Dictionary<long, (ulong Shelf, int Had, int Added, int Failed)> ShelfResults = new();
        internal readonly HashSet<long> StockedActivities = new();
        internal readonly HashSet<(long Activity, long Item)> StockedItems = new();
        internal readonly Dictionary<(long Activity, long Item), EntityRef> PendingTransfers = new();
        internal int HeroFrames;
        internal int OnlineSettleFrames;
        internal int RetryTicks;
        internal long HeroRaw;
        internal volatile bool ShelvesDone;
        internal bool ModsApplied;
        internal bool OnlineWaitLogged;
        internal bool ArmamentVerifyPending;
    }

    private static volatile ArsenalSession _session;
    private static int _generation;
    private static bool _staticQdbMutated;

    internal static bool IsSimulationActiveForFrame(Frame f) =>
        _enabled && f != null && ArsenalOnlinePeerGate.IsAllowedForFrame(f.Game?.IsOffline == true);

    internal static bool IsViewActive() =>
        _enabled && !_quitting && !ArsenalOnlinePeerGate.IsViewBlockedInOnlineRoom();

    private static void AfterCreateSystems()
    {
        _worldSimSeen = true;
        _session = null;
        ArsenalQdbSnapshot.ResetSessionBaseline();
        ResetWhipSimOwnership();
        ArsenalBucklerRepair.BeginSimulation();
        ResetErrorBudget();
        Write("session start generation=" + Interlocked.Increment(ref _generation));
    }

    private static ArsenalSession SessionFor(Frame f)
    {
        var ptr = f.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
        if (ptr == IntPtr.Zero) return null;
        if (_session?.Storage != ptr)
        {
            _session = new ArsenalSession { Storage = ptr };
        }
        return _session;
    }

    private static void Once(ArsenalSession session, string stage, Frame f, Action<Frame> work)
    {
        if (session.Completed.Contains(stage)) return;
        try { work(f); session.Completed.Add(stage); }
        catch (Exception e) { Error(stage, e); }
    }

    private static void ApplyPrefixPatches(Frame f, ArsenalSession s)
    {
        _staticQdbMutated = true;
        if (_config.EnablePlagueWhip) Once(s, "whip-balance", f, EnsureWhipBalanceFallback);
        if (_config.EnableShieldRunes) Once(s, "shield-templates", f, PatchShieldRuneTemplates);
        if (_config.EnablePlugAndPlayRunes) Once(s, "plug-templates", f, PatchPlugAndPlayRuneTemplates);
        Once(s, "equipment", f, PatchEquipmentAndConsumableTemplates);
        if (_config.EnableBleedSystem) Once(s, "bleed", f, PatchBleedEnchantments);
        if (_config.EnablePlagueWhip) Once(s, "whip-prefix", f, PatchPlagueWhipPrefix);
    }

    private static void ApplyPostfixPatches(Frame f, ArsenalSession s)
    {
        _staticQdbMutated = true;
        if (_config.EnableShieldRunes)
        {
            Once(s, "shield-sync", f, SyncShieldRuneData);
        }
        if (_config.EnablePlugAndPlayRunes) Once(s, "plug-sync", f, SyncPlugAndPlayRuneData);
        if (_config.EnablePlagueWhip)
        {
            Once(s, "whip-plague-runes", f, frame => EnsureWhipPlagueRuneCompatibility(frame, frame.InstanceDataStorage));
            Once(s, "whip-armament", f, frame =>
            {
                if (TryRegisterPlagueWhipArmament(frame, frame.InstanceDataStorage))
                    s.ArmamentVerifyPending = true;
            });
        }
        if (_config.EnableVendorStocking) Once(s, "vendor-tables", f, StockAllVendorTables);
        s.ModsApplied = true;
    }

    private static void BeforeContentInit(Frame __0)
    {
        _worldSimSeen = true;
        if (!_enabled || __0 == null) return;
        try
        {
            var s = SessionFor(__0);
            if (s == null) return;
            if (!IsSimulationActiveForFrame(__0))
            {
                if (_staticQdbMutated)
                {
                    int reverted = ArsenalQdbSnapshot.RevertAll(__0);
                    ArsenalBucklerRepair.ResetRegistration();
                    _staticQdbMutated = false;
                    Write("online-gate: reverted prior-session static QDB before init (reverted=" + reverted + ")");
                }
                if (!s.OnlineWaitLogged)
                {
                    s.OnlineWaitLogged = true;
                    Write("online-gate: deferring prefix patches until all peers match (" + ArsenalOnlinePeerGate.GetStatusSummary() + ")");
                }
                return;
            }
            int restoredDynamic = ArsenalQdbSnapshot.RestoreDanglingDynamicWeaponColliders(__0);
            if (restoredDynamic > 0)
                Write("content-init-prefix: restored dangling dynamic WeaponCollider refs=" + restoredDynamic);
            ApplyPrefixPatches(__0, s);
        }
        catch (Exception e) { Error("content-init-prefix", e); }
    }

    private static void AfterContentInit(Frame __0)
    {
        if (!_enabled || __0 == null) return;
        try
        {
            bool simActive = IsSimulationActiveForFrame(__0);
            if (_config.EnableShieldRunes && simActive)
            {
                ArsenalBucklerRepair.EnsureSimulationReady(__0);
            }
            var s = SessionFor(__0);
            if (s == null || !simActive)
            {
                return;
            }
            ApplyPostfixPatches(__0, s);
            Write("session initialized generation=" + _generation + " storage=" + s.Storage +
                  " completed=" + s.Completed.Count + " offline=" + (__0.Game?.IsOffline == true));
        }
        catch (Exception e) { Error("content-init-postfix", e); }
    }

    private static void AfterArmamentSystemInit(ArmamentSystem __instance, Frame __0)
    {
        if (!_enabled || __instance == null || __0 == null) return;
        try
        {
            ArsenalQdbSnapshot.CaptureArmamentBaseline(__instance);
            if (!IsSimulationActiveForFrame(__0) || !_config.EnablePlagueWhip) return;
            var s = SessionFor(__0);
            if (s == null || !s.ModsApplied) return;
            if (s.ArmamentVerifyPending)
            {
                s.ArmamentVerifyPending = false;
                VerifyRegisteredWhipArmament(__instance, __0);
            }
        }
        catch (Exception e) { Error("armament-init-postfix", e); }
    }

    private static void EnsureOnlineGateReconciled(Frame f, ArsenalSession s)
    {
        if (f == null || s == null || f.Game == null) return;
        bool allowed = IsSimulationActiveForFrame(f);
        if (s.ModsApplied && !allowed)
        {
            int reverted = ArsenalQdbSnapshot.RevertAll(f);
            ArsenalBucklerRepair.ResetRegistration();
            _staticQdbMutated = false;
            s.Completed.Clear();
            s.ShelfResults.Clear();
            s.StockedActivities.Clear();
            s.StockedItems.Clear();
            s.PendingTransfers.Clear();
            s.HeroFrames = 0;
            s.OnlineSettleFrames = 0;
            s.RetryTicks = 0;
            s.ShelvesDone = false;
            s.ModsApplied = false;
            s.OnlineWaitLogged = false;
            Write("online-gate REVERTED mid-session (reverted=" + reverted + ") status=" + ArsenalOnlinePeerGate.GetStatusSummary());
        }
        else if (!s.ModsApplied && allowed)
        {
            s.Completed.Clear();
            s.ShelvesDone = false;
            s.OnlineSettleFrames = 0;
            s.RetryTicks = 0;
            ApplyPrefixPatches(f, s);
            if (_config.EnableShieldRunes) ArsenalBucklerRepair.EnsureSimulationReady(f);
            ApplyPostfixPatches(f, s);
            if (s.ArmamentVerifyPending)
            {
                s.ArmamentVerifyPending = false;
                VerifyRegisteredWhipArmament(f.ArmamentSystem, f);
            }
            Write("online-gate APPLIED status=" + ArsenalOnlinePeerGate.GetStatusSummary());
        }
    }

    private static void AfterEndOfFrame(Frame __0)
    {
        if (!_enabled || __0 == null) return;
        var s = _session;
        if (s == null) return;

        if (s.RetryTicks <= 0)
        {
            try
            {
                if (__0.Game != null && s.ModsApplied != IsSimulationActiveForFrame(__0) &&
                    __0.InstanceDataStorage?.Pointer == s.Storage && __0.IsVerified)
                {
                    EnsureOnlineGateReconciled(__0, s);
                }
            }
            catch (Exception e)
            {
                s.RetryTicks = 300;
                Error("end-of-frame", e);
                return;
            }
        }

        if (s.ModsApplied)
        {
            try
            {
                if (__0.Game != null && IsSimulationActiveForFrame(__0))
                    ArsenalBucklerRepair.TickQuarantine(__0);
            }
            catch (Exception e) { Error("buckler-quarantine", e); }
        }

        if (!_config.EnableVendorStocking || s.ShelvesDone) return;
        if (s.RetryTicks > 0) { --s.RetryTicks; return; }

        try
        {
            if (__0.Game == null || !s.ModsApplied || !IsSimulationActiveForFrame(__0)) return;
            if (!__0.IsVerified || __0.InstanceDataStorage?.Pointer != s.Storage) return;

            if (__0.Game?.IsOffline == true)
            {
                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref s.HeroRaw)) };
                if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(__0, hero).IsValid)
                {
                    s.HeroFrames = 0;
                    return;
                }
                if (++s.HeroFrames < ArsenalPolicy.ShelfSettleFrames) return;
            }
            else
            {
                // Online all-peers-modded sessions must never depend on local _heroRaw: wait deterministically
                // on verified Quantum state (ActivePlayerCount > 0) so every peer executes on the same frame.
                if (__0.ActivePlayerCount <= 0)
                {
                    s.OnlineSettleFrames = 0;
                    return;
                }
                if (++s.OnlineSettleFrames < ArsenalPolicy.ShelfSettleFrames) return;
            }

            s.RetryTicks = 300;
            Once(s, "settled-vendor-tables", __0, StockAllVendorTables);
            if (!s.Completed.Contains("settled-vendor-tables")) return;
            s.ShelvesDone = StockLiveVendorShelves(__0, s);
        }
        catch (Exception e)
        {
            s.RetryTicks = 300;
            Error("end-of-frame", e);
        }
    }
}
