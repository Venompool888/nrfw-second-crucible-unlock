using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Registers a private BossRush playlist for the Fourth Trial statue:
    // Optional Keepers floor, then Broken Vow and the original reward room.
    internal static class FourthTrialRuntime
    {
        private static volatile bool _enabled;
        private static readonly HashSet<IntPtr> ReadyStorages = new HashSet<IntPtr>();
        private static readonly Dictionary<IntPtr, InfiniteDungeonPlaylist> OwnedPlaylists =
            new Dictionary<IntPtr, InfiniteDungeonPlaylist>();

        internal static bool Enabled => _enabled;

        internal static void Install()
        {
            var owner = new PatchOwner("NRFW.CrucibleUnlock.FourthTrialRuntime");
            try
            {
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(FourthTrialRuntime), postfix: nameof(AfterInit));
                _enabled = true;
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        private static void AfterInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            try
            {
                bool keepers = FourthKeepersRuntime.PrepareGame(__0);
                EnsurePlaylist(__0, keepers);
                ReadyStorages.Add(__0.InstanceDataStorage.Pointer);
                TrialRepairLog.Write("[fourth-trial] SIMULATION READY: " +
                    (keepers ? "Keepers council + " : "") + "Broken Vow + native reward; source=" +
                    FourthTrialPolicy.PrivatePlaylistGuid);
            }
            catch (Exception error)
            {
                Fail("Initialization failed: " + error);
            }
        }

        private static void EnsurePlaylist(Frame f, bool keepers)
        {
            var found = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
            if (found != null)
            {
                if (!OwnedPlaylists.ContainsKey(found.Pointer) || !MatchesPlaylist(found.TryCast<InfiniteDungeonPlaylist>(), keepers))
                    throw new InvalidOperationException("Fourth trial private playlist GUID collision.");
                return;
            }

            var original = f.Context.ResourceManager.GetAsset(new AssetGuid { Value = FourthTrialPolicy.TemplatePlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>()
                ?? throw new InvalidOperationException("Second trial playlist template missing.");
            var serializer = f.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(
                serializer, IAssetSerializerExtensions.AssetToByteArray(serializer, original));
            var copy = copies?.Length == 1 ? copies[0]?.TryCast<InfiniteDungeonPlaylist>() : null;
            if (copy == null || copy.Pointer == original.Pointer || copy.Entries == null ||
                copy.Entries.Count != FourthTrialPolicy.ExpectedTemplateEntries)
                throw new InvalidOperationException("Fourth trial playlist deep clone failed.");

            var reward = copy.Entries[copy.Entries.Count - 1];
            if (!reward.RandomizedFromType || (int)reward.FloorType != 4)
                throw new InvalidOperationException("Second trial reward entry changed.");

            RequireAsset<InfiniteDungeonFloorData>(f, FourthTrialPolicy.BossFloorGuid);
            RequireAsset<NuggetData>(f, FourthTrialPolicy.ExecutionerNuggetGuid);
            RequireAsset<WorldSpawnPointData>(f, FourthTrialPolicy.SpawnPointGuid);

            var entries = new Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry>();
            if (keepers)
            {
                RequireAsset<NuggetData>(f, FourthKeepersPolicy.BossRoomNuggetGuid);
                entries.Add(BossEntry(FourthKeepersPolicy.BossRoomNuggetGuid));
            }
            entries.Add(BossEntry(FourthTrialPolicy.ExecutionerNuggetGuid));
            entries.Add(reward);

            copy.Entries = entries;
            copy.PlaylistType = (InfiniteDungeonPlaylistType)2; // BossRush
            copy.SpawnPoint = new AssetRefWorldSpawnPointData { Id = new AssetGuid { Value = FourthTrialPolicy.SpawnPointGuid } };
            copy.RespiteRoomRange = default;
            copy.Path = keepers ? FourthKeepersPolicy.Path : FourthTrialPolicy.Path;
            copy.Guid = new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid };
            if (!MatchesPlaylist(copy, keepers))
                throw new InvalidOperationException("Prepared fourth trial private playlist mismatch.");

            copy.Guid = default;
            OwnedPlaylists.Add(copy.Pointer, copy);
            f.AddAsset(copy, new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
            var readback = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>();
            if (readback?.Pointer != copy.Pointer || !MatchesPlaylist(readback, keepers))
                throw new InvalidOperationException("Fourth trial private playlist readback failed.");
        }

        private static T RequireAsset<T>(Frame f, long guid) where T : AssetObject =>
            f.FindAsset<AssetObject>(new AssetGuid { Value = guid })?.TryCast<T>()
            ?? throw new InvalidOperationException("Missing fourth trial dependency " + typeof(T).Name + ":" + guid);

        private static InfiniteDungeonPlaylistEntry BossEntry(long nugget)
        {
            var nuggets = new Il2CppStructArray<AssetRefNuggetData>(1);
            nuggets[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = nugget } };
            return new InfiniteDungeonPlaylistEntry
            {
                RandomizedFromType = false,
                FloorType = (InfiniteDungeonFloorType)FourthKeepersPolicy.BossRoomFloorType,
                SpecificFloor = new AssetRefInfiniteDungeonFloorData
                {
                    Id = new AssetGuid { Value = FourthTrialPolicy.BossFloorGuid }
                },
                Nuggets = nuggets
            };
        }

        private static bool MatchesBoss(InfiniteDungeonPlaylistEntry entry, long nugget) =>
            entry != null && !entry.RandomizedFromType && (int)entry.FloorType == FourthKeepersPolicy.BossRoomFloorType &&
            entry.SpecificFloor.Id.Value == FourthTrialPolicy.BossFloorGuid &&
            entry.Nuggets?.Length == 1 && entry.Nuggets[0].Id.Value == nugget;

        private static bool MatchesPlaylist(InfiniteDungeonPlaylist p, bool keepers)
        {
            if (p == null || p.Guid.Value != FourthTrialPolicy.PrivatePlaylistGuid ||
                p.Path != (keepers ? FourthKeepersPolicy.Path : FourthTrialPolicy.Path) || (int)p.PlaylistType != 2 ||
                p.SpawnPoint.Id.Value != FourthTrialPolicy.SpawnPointGuid ||
                !p.DisableLootDrops || p.DisableHealingItemsUsage || p.DisableExperienceGain ||
                p.RespiteRoomRange.X != 0 || p.RespiteRoomRange.Y != 0 ||
                p.Entries == null || p.Entries.Count != FourthTrialPolicy.ExpectedEntries + (keepers ? 1 : 0))
                return false;

            if (keepers && !MatchesBoss(p.Entries[0], FourthKeepersPolicy.BossRoomNuggetGuid)) return false;
            int executioner = keepers ? 1 : 0;
            if (!MatchesBoss(p.Entries[executioner], FourthTrialPolicy.ExecutionerNuggetGuid)) return false;
            var reward = p.Entries[executioner + 1];
            return reward != null && reward.RandomizedFromType && (int)reward.FloorType == 4;
        }

        // ExcavationMode publishes permission only after seeing a running game and
        // its private DataStore. Never use a previous world's proof for an offering.
        internal static bool KeepersReadyForEntry(Frame frame)
        {
            var game = frame?.Game;
            return FourthKeepersRuntime.RouteActive && game != null && frame.InstanceDataStorage != null &&
                Nrfw.ExcavationModeGate.IsConfirmedOfflineSession(game.Pointer, frame.InstanceDataStorage.Pointer, game.IsOffline) &&
                ThirdTrialRuntime.IsFrameReady(frame);
        }

        internal static bool IsFrameReady(Frame frame)
        {
            if (!_enabled || frame?.InstanceDataStorage == null ||
                !ReadyStorages.Contains(frame.InstanceDataStorage.Pointer))
                return false;
            var playlist = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>();
            bool keepers = FourthKeepersRuntime.RouteActive;
            return playlist != null && OwnedPlaylists.ContainsKey(playlist.Pointer) && MatchesPlaylist(playlist, keepers) &&
                (!keepers || KeepersReadyForEntry(frame));
        }

        internal static InfiniteDungeonPlaylist ResolveReadyPlaylist(Frame f) =>
            IsFrameReady(f)
                ? f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid }).Cast<InfiniteDungeonPlaylist>()
                : null;

        internal static void Fail(string reason)
        {
            if (!_enabled) return;
            _enabled = false;
            TrialRepairLog.Write("[fourth-trial] UNAVAILABLE; fourth entrance sealed: " + reason);
        }

        internal static void StopWithoutNativeReads() => _enabled = false;
    }
}
