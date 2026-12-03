using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppQuantum;

namespace Arsenal
{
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
            internal int HeroFrames, RetryTicks;
            internal long HeroRaw;
            internal volatile bool ShelvesDone;
            internal bool CoopSkipLogged;
        }

        private static volatile ArsenalSession _session;
        private static int _generation;

        private static void AfterCreateSystems()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _worldSimSeen = true;
            _session = null;
            ArsenalBucklerRepair.BeginSimulation();
            ResetErrorBudget();
            Write("session start generation=" + Interlocked.Increment(ref _generation));
        }

        private static ArsenalSession SessionFor(Frame f)
        {
            var ptr = f.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
            if (ptr == IntPtr.Zero) return null;
            if (_session?.Storage != ptr) _session = new ArsenalSession { Storage = ptr };
            return _session;
        }

        private static void Once(ArsenalSession session, string stage, Frame f, Action<Frame> work)
        {
            if (session.Completed.Contains(stage)) return;
            try { work(f); session.Completed.Add(stage); }
            catch (Exception e) { Error(stage, e); }
        }

        private static void BeforeContentInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _worldSimSeen = true;
            if (!_enabled) return;
            try
            {
                var s = SessionFor(__0);
                if (s == null) return;
                if (_config.EnableShieldRunes) Once(s, "shield-templates", __0, PatchShieldRuneTemplates);
                if (_config.EnablePlugAndPlayRunes) Once(s, "plug-templates", __0, PatchPlugAndPlayRuneTemplates);
                Once(s, "equipment", __0, PatchEquipmentAndConsumableTemplates);
                if (_config.EnableBleedSystem) Once(s, "bleed", __0, PatchBleedEnchantments);
            }
            catch (Exception e) { Error("content-init-prefix", e); }
        }

        private static void AfterContentInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            try
            {
                if (_config.EnableShieldRunes) ArsenalBucklerRepair.EnsureSimulationReady(__0);
                var s = SessionFor(__0);
                if (s == null) return;
                if (_config.EnableShieldRunes) Once(s, "shield-sync", __0, SyncShieldRuneData);
                if (_config.EnablePlugAndPlayRunes) Once(s, "plug-sync", __0, SyncPlugAndPlayRuneData);
                if (_config.EnableVendorStocking) Once(s, "vendor-tables", __0, StockAllVendorTables);
                Write("session initialized generation=" + _generation + " storage=" + s.Storage + " completed=" + s.Completed.Count);
            }
            catch (Exception e) { Error("content-init-postfix", e); }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled) return;
            try { ArsenalBucklerRepair.TickQuarantine(__0); }
            catch (Exception e) { Error("buckler-quarantine", e); }
            var s = _session;
            if (!_config.EnableVendorStocking || s == null || s.ShelvesDone) return;
            if (s.RetryTicks > 0) { --s.RetryTicks; return; }
            try
            {
                if (__0 == null || !__0.IsVerified || __0.InstanceDataStorage?.Pointer != s.Storage) return;
                if (__0.Game?.IsOffline != true)
                {
                    if (!s.CoopSkipLogged) Write("live shelf skipped: offline not confirmed generation=" + _generation);
                    s.CoopSkipLogged = true;
                    s.RetryTicks = ArsenalPolicy.ShelfSettleFrames;
                    return;
                }
                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref s.HeroRaw)) };
                if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(__0, hero).IsValid) { s.HeroFrames = 0; return; }
                if (++s.HeroFrames < ArsenalPolicy.ShelfSettleFrames) return;
                s.RetryTicks = 300;
                // TownEconomy can add inheritance edges at its first verified frame, after OnInit.
                Once(s, "settled-vendor-tables", __0, StockAllVendorTables);
                if (!s.Completed.Contains("settled-vendor-tables")) return;
                s.ShelvesDone = StockLiveVendorShelves(__0, s);
            }
            catch (Exception e) { s.RetryTicks = 300; Error("end-of-frame", e); }
        }
    }
}
