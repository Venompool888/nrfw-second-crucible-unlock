using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Registers a private BossRush playlist for the Fourth Trial statue:
    // Entry 0 = Broken Vow (executionerBossFight), Entry 1 = Native Reward Room.
    internal static class FourthTrialRuntime
    {
        private static volatile bool _enabled;
        private static readonly HashSet<IntPtr> ReadyStorages = new HashSet<IntPtr>();
        private static readonly Dictionary<IntPtr, InfiniteDungeonPlaylist> OwnedPlaylists =
            new Dictionary<IntPtr, InfiniteDungeonPlaylist>();
        private static FourthTrialResolvedPlan _activePlan;

        internal static bool Enabled => _enabled;

        internal static void Install()
        {
            var owner = new PatchOwner("NRFW.CrucibleUnlock.FourthTrialRuntime");
            try
            {
                // Priority.Low (200) runs after ThirdTrialRuntime and overlay plugins (e.g., WingedMother)
                // so custom dynamic NPCs are already registered when the opening boss is resolved.
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(FourthTrialRuntime), postfix: nameof(AfterInit), priority: 200);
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
            BossRoomEncounterRuntime.ResetGame();
            try
            {
                _activePlan = ResolvePlanForGame(__0);
                EnsurePlaylist(__0);
                ReadyStorages.Add(__0.InstanceDataStorage.Pointer);
                TrialRepairLog.Write("[fourth-trial] SIMULATION READY: " + DescribeActiveRoute() + "; source=" +
                    FourthTrialPolicy.PrivatePlaylistGuid);
            }
            catch (Exception error)
            {
                Fail("Initialization failed: " + error);
            }
        }

        private static FourthTrialResolvedPlan ResolvePlanForGame(Frame f)
        {
            bool isOffline = false;
            try { isOffline = f.Game != null && f.Game.IsOffline; }
            catch (Exception) { }

            if (!isOffline)
            {
                var onlinePlan = FourthTrialOpeningConfigPolicy.ResolvePlan(
                    null, isOffline: false, keepersAvailable: false, null, out string onlineNote);
                TrialRepairLog.Write("[fourth-trial] route=classic (" + onlineNote + ")");
                return onlinePlan;
            }

            var config = FourthTrialConfigRuntime.GetCurrentOrReload(
                msg => TrialRepairLog.Write(msg),
                warn => TrialRepairLog.Write("[fourth-config] WARN " + warn));

            var plan = FourthTrialOpeningConfigPolicy.ResolvePlan(
                config,
                isOffline: true,
                keepersAvailable: false,
                FourthTrialBossApi.TryCreateRegisteredPreset,
                out string note);

            if (!string.IsNullOrEmpty(note))
                TrialRepairLog.Write("[fourth-trial] config note: " + note);

            if (plan.RouteKind == FourthTrialRouteKind.CustomBossRoom && plan.CustomEncounterSpec != null)
            {
                try
                {
                    RequireAsset<InfiniteDungeonFloorData>(f, plan.OpeningFloorGuid);
                    if (plan.OpeningNuggetGuids != null)
                        foreach (long n in plan.OpeningNuggetGuids) RequireAsset<NuggetData>(f, n);
                    BossRoomEncounterRuntime.PrepareGame(f, new[] { plan.CustomEncounterSpec });
                    TrialRepairLog.Write("[fourth-trial] route=custom preset=" + plan.PresetKey +
                        " id=" + plan.CustomEncounterSpec.Id +
                        " members=" + (plan.CustomEncounterSpec.Members?.Length ?? 0) +
                        " includeBrokenVow=" + plan.IncludeBrokenVow);
                    return plan;
                }
                catch (Exception ex)
                {
                    BossRoomEncounterRuntime.ResetGame();
                    TrialRepairLog.Write("[fourth-trial] custom preset '" + plan.PresetKey + "' unavailable (" +
                        ex.Message + "); falling back to classic Broken Vow");
                    return FourthTrialOpeningConfigPolicy.ResolvePlan(
                        new FourthTrialOpeningConfig { Enabled = true, Preset = "broken_vow", IncludeBrokenVow = false },
                        isOffline: true, keepersAvailable: false, null, out _);
                }
            }

            if (plan.RouteKind == FourthTrialRouteKind.NativeBossNugget)
            {
                try
                {
                    RequireAsset<InfiniteDungeonFloorData>(f, plan.OpeningFloorGuid);
                    if (plan.OpeningNuggetGuids != null)
                        foreach (long n in plan.OpeningNuggetGuids) RequireAsset<NuggetData>(f, n);
                    TrialRepairLog.Write("[fourth-trial] route=native-boss preset=" + plan.PresetKey +
                        " includeBrokenVow=" + plan.IncludeBrokenVow);
                    return plan;
                }
                catch (Exception ex)
                {
                    TrialRepairLog.Write("[fourth-trial] native preset '" + plan.PresetKey + "' missing dependency (" +
                        ex.Message + "); falling back to classic Broken Vow");
                    return FourthTrialOpeningConfigPolicy.ResolvePlan(
                        new FourthTrialOpeningConfig { Enabled = true, Preset = "broken_vow", IncludeBrokenVow = false },
                        isOffline: true, keepersAvailable: false, null, out _);
                }
            }

            return plan;
        }

        private static string DescribeActiveRoute()
        {
            var plan = _activePlan;
            if (plan == null || plan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow)
                return "Broken Vow 1-boss direct BossRush + native reward";
            return "Custom opening boss (" + plan.PresetKey + "/" + plan.EncounterId + ")" +
                (plan.IncludeBrokenVow ? " + Broken Vow" : "") + " BossRush + native reward";
        }

        private static void EnsurePlaylist(Frame f)
        {
            var plan = _activePlan ?? FourthTrialOpeningConfigPolicy.ResolvePlan(null, false, false, null, out _);
            var found = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
            if (found != null)
            {
                if (!OwnedPlaylists.ContainsKey(found.Pointer) || !MatchesPlaylist(found.TryCast<InfiniteDungeonPlaylist>()))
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

            RequireAsset<WorldSpawnPointData>(f, FourthTrialPolicy.SpawnPointGuid);

            var entries = new Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry>();
            if (plan.RouteKind != FourthTrialRouteKind.ClassicBrokenVow &&
                plan.OpeningNuggetGuids != null && plan.OpeningNuggetGuids.Length > 0)
            {
                long openingFloor = plan.OpeningFloorGuid != 0 ? plan.OpeningFloorGuid : FourthTrialPolicy.BossFloorGuid;
                RequireAsset<InfiniteDungeonFloorData>(f, openingFloor);
                var openingNuggets = new Il2CppStructArray<AssetRefNuggetData>(plan.OpeningNuggetGuids.Length);
                for (int i = 0; i < plan.OpeningNuggetGuids.Length; ++i)
                {
                    RequireAsset<NuggetData>(f, plan.OpeningNuggetGuids[i]);
                    openingNuggets[i] = new AssetRefNuggetData { Id = new AssetGuid { Value = plan.OpeningNuggetGuids[i] } };
                }
                entries.Add(new InfiniteDungeonPlaylistEntry
                {
                    RandomizedFromType = false,
                    FloorType = (InfiniteDungeonFloorType)4,
                    SpecificFloor = new AssetRefInfiniteDungeonFloorData
                    {
                        Id = new AssetGuid { Value = openingFloor }
                    },
                    Nuggets = openingNuggets
                });
            }

            if (plan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow || plan.IncludeBrokenVow)
            {
                RequireAsset<InfiniteDungeonFloorData>(f, FourthTrialPolicy.BossFloorGuid);
                RequireAsset<NuggetData>(f, FourthTrialPolicy.ExecutionerNuggetGuid);
                var nuggets = new Il2CppStructArray<AssetRefNuggetData>(1);
                nuggets[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = FourthTrialPolicy.ExecutionerNuggetGuid } };
                entries.Add(new InfiniteDungeonPlaylistEntry
                {
                    RandomizedFromType = false,
                    FloorType = (InfiniteDungeonFloorType)4,
                    SpecificFloor = new AssetRefInfiniteDungeonFloorData
                    {
                        Id = new AssetGuid { Value = FourthTrialPolicy.BossFloorGuid }
                    },
                    Nuggets = nuggets
                });
            }
            entries.Add(reward);

            copy.Entries = entries;
            copy.PlaylistType = (InfiniteDungeonPlaylistType)2; // BossRush
            copy.SpawnPoint = new AssetRefWorldSpawnPointData { Id = new AssetGuid { Value = FourthTrialPolicy.SpawnPointGuid } };
            copy.RespiteRoomRange = default;
            copy.Path = string.IsNullOrWhiteSpace(plan.PlaylistPath) ? FourthTrialPolicy.Path : plan.PlaylistPath;
            copy.Guid = new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid };
            if (!MatchesPlaylist(copy))
                throw new InvalidOperationException("Prepared fourth trial private playlist mismatch.");

            copy.Guid = default;
            OwnedPlaylists.Add(copy.Pointer, copy);
            f.AddAsset(copy, new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
            var readback = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>();
            if (readback?.Pointer != copy.Pointer || !MatchesPlaylist(readback))
                throw new InvalidOperationException("Fourth trial private playlist readback failed.");
        }

        private static T RequireAsset<T>(Frame f, long guid) where T : AssetObject =>
            f.FindAsset<AssetObject>(new AssetGuid { Value = guid })?.TryCast<T>()
            ?? throw new InvalidOperationException("Missing fourth trial dependency " + typeof(T).Name + ":" + guid);

        private static bool MatchesPlaylist(InfiniteDungeonPlaylist p)
        {
            var plan = _activePlan ?? FourthTrialOpeningConfigPolicy.ResolvePlan(null, false, false, null, out _);
            string expectedPath = string.IsNullOrWhiteSpace(plan.PlaylistPath) ? FourthTrialPolicy.Path : plan.PlaylistPath;
            int expectedEntries = plan.TotalFloorCount;
            if (p == null || p.Guid.Value != FourthTrialPolicy.PrivatePlaylistGuid ||
                p.Path != expectedPath || (int)p.PlaylistType != 2 ||
                p.SpawnPoint.Id.Value != FourthTrialPolicy.SpawnPointGuid ||
                !p.DisableLootDrops || p.DisableHealingItemsUsage || p.DisableExperienceGain ||
                p.RespiteRoomRange.X != 0 || p.RespiteRoomRange.Y != 0 ||
                p.Entries == null || p.Entries.Count != expectedEntries)
                return false;

            int idx = 0;
            if (plan.RouteKind != FourthTrialRouteKind.ClassicBrokenVow &&
                plan.OpeningNuggetGuids != null && plan.OpeningNuggetGuids.Length > 0)
            {
                long expectedFloor = plan.OpeningFloorGuid != 0 ? plan.OpeningFloorGuid : FourthTrialPolicy.BossFloorGuid;
                var opening = p.Entries[idx++];
                if (opening == null || opening.RandomizedFromType || (int)opening.FloorType != 4 ||
                    opening.SpecificFloor.Id.Value != expectedFloor ||
                    opening.Nuggets == null || opening.Nuggets.Length != plan.OpeningNuggetGuids.Length)
                    return false;
                for (int i = 0; i < plan.OpeningNuggetGuids.Length; ++i)
                    if (opening.Nuggets[i].Id.Value != plan.OpeningNuggetGuids[i]) return false;
            }

            if (plan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow || plan.IncludeBrokenVow)
            {
                var boss = p.Entries[idx++];
                if (boss == null || boss.RandomizedFromType || (int)boss.FloorType != 4 ||
                    boss.SpecificFloor.Id.Value != FourthTrialPolicy.BossFloorGuid ||
                    boss.Nuggets == null || boss.Nuggets.Length != 1 ||
                    boss.Nuggets[0].Id.Value != FourthTrialPolicy.ExecutionerNuggetGuid)
                    return false;
            }

            var reward = p.Entries[idx];
            return reward != null && reward.RandomizedFromType && (int)reward.FloorType == 4;
        }

        internal static bool IsFrameReady(Frame frame)
        {
            if (!_enabled || frame?.InstanceDataStorage == null ||
                !ReadyStorages.Contains(frame.InstanceDataStorage.Pointer))
                return false;
            var playlist = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>();
            return playlist != null && OwnedPlaylists.ContainsKey(playlist.Pointer) && MatchesPlaylist(playlist);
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
