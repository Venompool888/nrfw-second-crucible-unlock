using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        private static readonly Dictionary<long, Action> ItemUndo = new();
        private static readonly Dictionary<long, Action> StrategyUndo = new();
        private static readonly List<Action> RowUndo = new();

        private static void Release(ref Action restore)
        {
            restore?.Invoke();
            restore = null;
        }

        private static void RememberItem(long guid, HeroItemData item)
        {
            if (ItemUndo.ContainsKey(guid)) return;
            bool approved = item.ThomasApproved, sold = item.CanBeSold, dropped = item.CanBeDropped;
            int value = item.BaseItemValue;
            ItemUndo.Add(guid, () =>
            {
                if (!approved) item.ThomasApproved = false;
                if (!sold) item.CanBeSold = false;
                if (!dropped) item.CanBeDropped = false;
                if (value <= 0 && item.BaseItemValue == PvpArenaPolicy.FallbackArmorBaseItemValue) item.BaseItemValue = value;
            });
        }

        private static void RememberRows(RewardVendorTableData table, Il2CppReferenceArray<VendorTableData.VendorTableItem> expanded, int start)
        {
            // Keep the wrappers alive as well as their identities until removal.
            var ours = new Dictionary<IntPtr, VendorTableData.VendorTableItem>();
            for (int i = start; i < expanded.Length; i++) { var row = expanded[i]; ours.Add(row.Pointer, row); }
            RowUndo.Add(() =>
            {
                var current = table.Items;
                if (current == null) return;
                var keep = new List<VendorTableData.VendorTableItem>();
                for (int i = 0; i < current.Length; i++)
                {
                    var row = current[i];
                    if (row == null || !ours.ContainsKey(row.Pointer)) keep.Add(row);
                }
                if (current.Length != keep.Count)
                    table.Items = new Il2CppReferenceArray<VendorTableData.VendorTableItem>(keep.ToArray());
            });
        }

        private static void RememberStrategy(MatchmakingPVPDirectorStrategyData strategy)
        {
            long guid = strategy.Guid.Value;
            if (StrategyUndo.ContainsKey(guid)) return;
            bool bypass = strategy.BypassMatchmakingCheck, rematch = strategy.OnlyRequireOneReadyRematch;
            StrategyUndo.Add(guid, () => { strategy.BypassMatchmakingCheck = bypass; strategy.OnlyRequireOneReadyRematch = rematch; });
        }

        private static void RestoreStrategies()
        {
            foreach (var restore in StrategyUndo.Values) restore();
            StrategyUndo.Clear(); LoggedBypassStrategies.Clear();
        }
        private static void RestoreArmor()
        {
            foreach (var restore in RowUndo) restore();
            RowUndo.Clear();
            foreach (var restore in ItemUndo.Values) restore();
            ItemUndo.Clear(); _injectedStockTableCount = 0;
        }
        private static void RestoreShared()
        {
            try { Release(ref _restoreDuel); }
            finally
            {
                try { Release(ref _restoreArena); }
                finally { try { RestoreStrategies(); } finally { RestoreArmor(); } }
            }
        }
    }
}
