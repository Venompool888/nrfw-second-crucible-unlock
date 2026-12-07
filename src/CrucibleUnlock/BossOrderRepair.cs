using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Applies the configured second-trial boss order to the shipped playlist asset.
    //
    // Only the nugget (encounter content) of each boss slot changes. Every slot keeps its own
    // FloorType, SpecificFloor and any other native fields, and the reward entry is untouched,
    // so the native generator, checkpoint placement and the third trial's template clone see
    // the same playlist shape as before. Runs after InitializeContentSystem.OnInit, before any
    // run is generated. All players in a session must use the same order (simulation data).
    internal static class BossOrderRepair
    {
        private sealed class Capture
        {
            internal long[] OriginalNuggets;   // per slot, as shipped
            internal int[] TemplateSlots;      // per slot, native boss index
        }

        private static PatchOwner _harmony;
        private static int[] _order;           // configured boss per floor; null = native order
        private static bool _enabled;
        private static int _errors;
        private static readonly Dictionary<IntPtr, Capture> Captures = new();

        public static void Configure(int[] order)
        {
            _order = order == null || BossOrderPolicy.IsNative(order) ? null : (int[])order.Clone();
        }

        public static void Install()
        {
            if (_order == null)
            {
                TrialRepairLog.Write("[boss-order] native order; playlist untouched");
                return;
            }
            var owner = new PatchOwner("NRFW.CrucibleUnlock.BossOrder");
            try
            {
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) },
                    typeof(BossOrderRepair), postfix: nameof(AfterInit));
                _harmony = owner; _enabled = true;
                TrialRepairLog.Write("[boss-order] installed; order=" + BossOrderPolicy.Describe(_order));
            }
            catch { _enabled = false; owner.UnpatchSelf(); throw; }
        }

        private static void AfterInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            try { Apply(__0); }
            catch (Exception e)
            {
                if (++_errors <= 3) TrialRepairLog.Write("[boss-order] ERROR " + e.GetType().Name + ": " + e.Message);
                if (_errors >= 3) { _enabled = false; TrialRepairLog.Write("[boss-order] disabled after errors; restart required"); }
            }
        }

        private static void Apply(Frame f)
        {
            var playlist = f.Context.ResourceManager.GetAsset(new AssetGuid { Value = TrialRepairPolicy.PlaylistGuid })?.TryCast<InfiniteDungeonPlaylist>();
            if (playlist == null) { TrialRepairLog.Write("[boss-order] SKIP second trial playlist missing"); return; }
            var entries = playlist.Entries;
            if (entries == null) { TrialRepairLog.Write("[boss-order] SKIP playlist entries missing"); return; }

            long[] current = ReadSlotNuggets(entries);
            if (!Captures.TryGetValue(playlist.Pointer, out var capture) || !Matches(current, capture, out _))
            {
                // First sight of this asset object (or an unknown state): accept only the shipped shape.
                capture = CaptureTemplate(entries);
                if (capture == null) return;
                Captures[playlist.Pointer] = capture;
            }

            int[] sources = BossOrderPolicy.SourceSlots(capture.TemplateSlots, _order);
            if (sources == null) { TrialRepairLog.Write("[boss-order] SKIP source mapping failed"); return; }
            var desired = new long[BossOrderPolicy.BossSlots];
            for (int i = 0; i < desired.Length; ++i) desired[i] = capture.OriginalNuggets[sources[i]];
            if (Same(current, desired)) { TrialRepairLog.Write("[boss-order] already applied; order=" + BossOrderPolicy.Describe(_order)); return; }

            for (int i = 0; i < BossOrderPolicy.BossSlots; ++i)
            {
                var nuggets = new Il2CppStructArray<AssetRefNuggetData>(1);
                nuggets[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = desired[i] } };
                entries[i].Nuggets = nuggets;
            }

            long[] readback = ReadSlotNuggets(entries);
            if (!Same(readback, desired))
            {
                // Never leave a half-written order behind.
                WriteNuggets(entries, capture.OriginalNuggets);
                bool restored = Same(ReadSlotNuggets(entries), capture.OriginalNuggets);
                _enabled = false;
                TrialRepairLog.Write("[boss-order] DISABLED readback mismatch; native order restored=" + restored);
                return;
            }
            var floors = new string[BossOrderPolicy.BossSlots];
            for (int i = 0; i < floors.Length; ++i)
                floors[i] = (i + 1) + ":" + BossOrderPolicy.Keys[_order[i]] + "(" + desired[i] + ")";
            TrialRepairLog.Write("[boss-order] APPLIED " + string.Join(", ", floors) + "; reward unchanged");
        }

        private static Capture CaptureTemplate(Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry> entries)
        {
            int count = entries.Count;
            var randomized = new bool[count];
            var floorTypes = new int[count];
            var floorGuids = new long[count];
            var nuggets = new long[count][];
            for (int i = 0; i < count; ++i)
            {
                var e = entries[i];
                randomized[i] = e.RandomizedFromType;
                floorTypes[i] = (int)e.FloorType;
                floorGuids[i] = e.SpecificFloor.Id.Value;
                var n = e.Nuggets;
                if (n == null) { nuggets[i] = null; continue; }
                nuggets[i] = new long[n.Length];
                for (int j = 0; j < n.Length; ++j) nuggets[i][j] = n[j].Id.Value;
            }
            int[] slots = BossOrderPolicy.MapTemplate(count, randomized, floorTypes, floorGuids, nuggets, out string reason);
            if (slots == null)
            {
                TrialRepairLog.Write("[boss-order] SKIP playlist shape changed; native order kept: " + reason);
                return null;
            }
            var original = new long[BossOrderPolicy.BossSlots];
            for (int i = 0; i < original.Length; ++i) original[i] = nuggets[i][0];
            TrialRepairLog.Write("[boss-order] captured template; slots=" + BossOrderPolicy.Describe(slots));
            return new Capture { OriginalNuggets = original, TemplateSlots = slots };
        }

        private static long[] ReadSlotNuggets(Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry> entries)
        {
            if (entries.Count != BossOrderPolicy.TemplateEntryCount) return null;
            var result = new long[BossOrderPolicy.BossSlots];
            for (int i = 0; i < result.Length; ++i)
            {
                var n = entries[i].Nuggets;
                if (n == null || n.Length != 1) return null;
                result[i] = n[0].Id.Value;
            }
            return result;
        }

        private static void WriteNuggets(Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry> entries, long[] values)
        {
            for (int i = 0; i < values.Length; ++i)
            {
                var nuggets = new Il2CppStructArray<AssetRefNuggetData>(1);
                nuggets[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = values[i] } };
                entries[i].Nuggets = nuggets;
            }
        }

        // The asset still belongs to this capture if it shows either the shipped nuggets or a
        // permutation/selection drawn only from them (an order this process applied earlier).
        private static bool Matches(long[] current, Capture capture, out bool original)
        {
            original = false;
            if (current == null || capture == null) return false;
            original = Same(current, capture.OriginalNuggets);
            foreach (long n in current) if (Array.IndexOf(capture.OriginalNuggets, n) < 0) return false;
            return true;
        }

        private static bool Same(long[] a, long[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; ++i) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
