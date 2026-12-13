using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    public enum TrialDependencyKind { Floor = 0, Nugget = 1, SpawnPoint = 2 }

    public readonly struct TrialDependency
    {
        public TrialDependency(long guid, TrialDependencyKind kind) { Guid = guid; Kind = kind; }
        public long Guid { get; }
        public TrialDependencyKind Kind { get; }
    }

    // T-043: the Frame content each private trial source must have. Pure managed data
    // built from the plugin's constants and embedded catalogs, which are identical on
    // every peer running the same Crucible Unlock build.
    public static class TrialReadinessSpecs
    {
        // Static (ResourceManager) assets the private entries point at. They are part
        // of the game build, so their presence is the same on every peer.
        public static TrialDependency[] FourthStaticDependencies() => new[]
        {
            new TrialDependency(FourthTrialPolicy.BossFloorGuid, TrialDependencyKind.Floor),
            new TrialDependency(FourthTrialPolicy.ExecutionerNuggetGuid, TrialDependencyKind.Nugget),
            new TrialDependency(FourthTrialPolicy.SpawnPointGuid, TrialDependencyKind.SpawnPoint)
        };

        // Entry 0 = Broken Vow boss floor + Executioner nugget; entry 1 = the native
        // randomized reward copied from the second-trial template.
        public static TrialPlaylistSpec FourthPlaylist() => new TrialPlaylistSpec
        {
            Guid = FourthTrialPolicy.PrivatePlaylistGuid,
            Path = FourthTrialPolicy.Path,
            PlaylistType = 2, // BossRush
            SpawnPoint = FourthTrialPolicy.SpawnPointGuid,
            DisableLootDrops = true,
            DisableHealingItemsUsage = false,
            DisableExperienceGain = false,
            RespiteX = 0,
            RespiteY = 0,
            Entries = new[]
            {
                new TrialPlaylistEntrySpec
                {
                    RandomizedFromType = false, FloorType = 4, SpecificFloor = FourthTrialPolicy.BossFloorGuid,
                    Nuggets = new[] { FourthTrialPolicy.ExecutionerNuggetGuid }
                },
                new TrialPlaylistEntrySpec { RandomizedFromType = true, FloorType = 4, CheckFloorAndNuggets = false }
            }
        };

        // T-089 Keepers route (offline games): the classic BossRush dependencies plus darakBossFight
        // nugget for Floor 1 (reusing BossFloorGuid).
        public static TrialDependency[] FourthKeepersStaticDependencies()
        {
            var result = new List<TrialDependency>(FourthStaticDependencies());
            foreach (long nugget in FourthKeepersPolicy.EntryNuggetGuids) result.Add(new TrialDependency(nugget, TrialDependencyKind.Nugget));
            return result.ToArray();
        }

        // Entry 0 = Keepers council boss room (BossC + darakBossFight); entry 1 = Broken Vow boss floor;
        // entry 2 = the native randomized reward. Same GUID as the classic route, its own Path.
        public static TrialPlaylistSpec FourthKeepersPlaylist()
        {
            var classic = FourthPlaylist();
            classic.Path = FourthKeepersPolicy.Path;
            classic.Entries = new[]
            {
                new TrialPlaylistEntrySpec
                {
                    RandomizedFromType = false, FloorType = FourthKeepersPolicy.BossRoomFloorType,
                    SpecificFloor = FourthKeepersPolicy.BossFloorGuid, Nuggets = FourthKeepersPolicy.EntryNuggetGuids
                },
                classic.Entries[0],
                classic.Entries[1]
            };
            return classic;
        }

        public static TrialDependency[] FourthCustomStaticDependencies(FourthTrialResolvedPlan plan)
        {
            if (plan == null || plan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow)
                return FourthStaticDependencies();
            if (plan.RouteKind == FourthTrialRouteKind.KeepersCouncil && plan.IncludeBrokenVow)
                return FourthKeepersStaticDependencies();

            var result = new List<TrialDependency>();
            if (plan.IncludeBrokenVow)
                result.AddRange(FourthStaticDependencies());
            else
                result.Add(new TrialDependency(FourthTrialPolicy.SpawnPointGuid, TrialDependencyKind.SpawnPoint));

            if (plan.OpeningFloorGuid != 0)
                result.Add(new TrialDependency(plan.OpeningFloorGuid, TrialDependencyKind.Floor));
            if (plan.OpeningNuggetGuids != null)
            {
                foreach (long nugget in plan.OpeningNuggetGuids)
                    if (nugget != 0) result.Add(new TrialDependency(nugget, TrialDependencyKind.Nugget));
            }
            return result.ToArray();
        }

        public static TrialPlaylistSpec FourthCustomPlaylist(FourthTrialResolvedPlan plan)
        {
            if (plan == null || plan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow)
                return FourthPlaylist();
            if (plan.RouteKind == FourthTrialRouteKind.KeepersCouncil && plan.IncludeBrokenVow)
                return FourthKeepersPlaylist();

            var classic = FourthPlaylist();
            var entries = new List<TrialPlaylistEntrySpec>();
            if (plan.OpeningNuggetGuids != null && plan.OpeningNuggetGuids.Length > 0)
            {
                entries.Add(new TrialPlaylistEntrySpec
                {
                    RandomizedFromType = false,
                    FloorType = 4,
                    SpecificFloor = plan.OpeningFloorGuid != 0 ? plan.OpeningFloorGuid : FourthTrialPolicy.BossFloorGuid,
                    Nuggets = (long[])plan.OpeningNuggetGuids.Clone()
                });
            }
            if (plan.IncludeBrokenVow)
                entries.Add(classic.Entries[0]);
            entries.Add(classic.Entries[1]);

            classic.Path = string.IsNullOrWhiteSpace(plan.PlaylistPath) ? FourthTrialPolicy.Path : plan.PlaylistPath;
            classic.Entries = entries.ToArray();
            return classic;
        }

        // Seven fixed dual-enemy Arena entries (full ordered nugget lists) plus the
        // native randomized reward. Roguelite type, third spawn point, respite 5/5.
        public static TrialPlaylistSpec ThirdPlaylist(ThirdTrialCatalog rooms)
        {
            if (rooms?.Stages == null) throw new ArgumentNullException(nameof(rooms));
            var entries = new TrialPlaylistEntrySpec[rooms.Stages.Length + 1];
            for (int i = 0; i < rooms.Stages.Length; ++i)
            {
                var stage = rooms.Stages[i];
                entries[i] = new TrialPlaylistEntrySpec
                {
                    RandomizedFromType = false, FloorType = 2, SpecificFloor = stage.FloorGuid,
                    Nuggets = (long[])stage.EntryNuggetGuids.Clone()
                };
            }
            entries[rooms.Stages.Length] = new TrialPlaylistEntrySpec { RandomizedFromType = true, FloorType = 4, CheckFloorAndNuggets = false };
            return new TrialPlaylistSpec
            {
                Guid = ThirdTrialPolicy.PlaylistGuid,
                Path = ThirdTrialPolicy.Path,
                PlaylistType = 1, // Roguelite
                SpawnPoint = ThirdTrialPolicy.SpawnPointGuid,
                DisableLootDrops = true,
                DisableHealingItemsUsage = false,
                DisableExperienceGain = false,
                RespiteX = 5,
                RespiteY = 5,
                Entries = entries
            };
        }

        public static TrialDependency[] ThirdStaticDependencies(ThirdTrialCatalog rooms)
        {
            if (rooms?.Stages == null) throw new ArgumentNullException(nameof(rooms));
            var result = new List<TrialDependency>();
            foreach (var stage in rooms.Stages)
            {
                result.Add(new TrialDependency(stage.FloorGuid, TrialDependencyKind.Floor));
                foreach (long nugget in stage.EntryNuggetGuids) result.Add(new TrialDependency(nugget, TrialDependencyKind.Nugget));
            }
            result.Add(new TrialDependency(ThirdTrialPolicy.SpawnPointGuid, TrialDependencyKind.SpawnPoint));
            return result.ToArray();
        }

        public static TrialNpcSpec[] ThirdNpcs(EnemyRestorationCatalog catalog)
        {
            if (catalog?.Profiles == null) throw new ArgumentNullException(nameof(catalog));
            var result = new TrialNpcSpec[catalog.Profiles.Length];
            for (int i = 0; i < result.Length; ++i)
            {
                var p = catalog.Profiles[i];
                result[i] = new TrialNpcSpec
                {
                    Key = p.Key,
                    NpcGuid = p.NpcGuid,
                    NpcPath = p.Path("npc"),
                    Host = p.HostGuid,
                    Controller = p.ControllerGuid,
                    Team = p.TeamGuid,
                    ControllerPath = p.Path("controller")
                };
            }
            return result;
        }
    }
}
