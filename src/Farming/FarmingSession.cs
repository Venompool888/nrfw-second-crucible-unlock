using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Il2CppQuantum;

namespace Farming;

public sealed partial class FarmingMod
{
    private sealed class CustomToolState
    {
        internal CustomToolSpec Spec;
        internal ToolItemData Asset;
        internal volatile bool ViewReady;
    }

    private sealed class FarmingSession
    {
        internal IntPtr Storage, Manager;
        internal readonly Dictionary<long, CustomToolState> Tools = new();
        internal readonly Dictionary<ulong, SpawnedPlotRecord> Plots = new();
        internal readonly FarmCommands Commands = new();
        internal readonly ConcurrentQueue<SpawnedPlotRecord> Notices = new();
        internal readonly HashSet<int> CompleteShelves = new(), CompleteTables = new();
        internal readonly HashSet<(int Level, long Guid)> ShelfItems = new();
        internal readonly Dictionary<(int Level, long Guid), EntityRef> PendingShelfItems = new();
        internal FarmCommands.Binding StableHero;
        internal volatile int PlotCount;
        internal FarmPlotLease Rollback;
        internal int HeroFrames, TableDelay, ShelfDelay, WaterDelay, GrantDelay;
        internal readonly HashSet<long> AutoGrant = new(), HubGrant = new(), UncertainGrants = new();
        internal bool ShelvesToppedUp, StockWritten, StarterGrantAttempted, WaterFillInitialized, ViewWaitLogged;
        internal int NextPlotSequence, PublishedRows, RetireTick;
        internal bool BudgetLogged;
        internal bool ToolsViewReady
        {
            get
            {
                if (Tools.Count < FarmingPolicy.CustomTools.Length) return false;
                foreach (var t in Tools.Values) if (!t.ViewReady) return false;
                return true;
            }
        }
    }
}
