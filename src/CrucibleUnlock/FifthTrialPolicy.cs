using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    public sealed class BossHordeDirectorSpec
    {
        public int WaveIndex { get; }
        public string Name { get; }
        public long StrategyGuid { get; }
        public int ZoneGuid { get; }
        public long[] WaveControlledSpawnerIds { get; }
        public int BossBattleType { get; }
        public bool CreateAiCoordinator { get; }
        public long AiCoordinatorGuid { get; }
        public bool HasWorldEventDefeatFlag { get; }

        public BossHordeDirectorSpec(
            int waveIndex,
            string name,
            long strategyGuid,
            int zoneGuid,
            long[] waveControlledSpawnerIds,
            int bossBattleType,
            bool createAiCoordinator,
            long aiCoordinatorGuid,
            bool hasWorldEventDefeatFlag)
        {
            WaveIndex = waveIndex;
            Name = name ?? throw new ArgumentNullException(nameof(name));
            StrategyGuid = strategyGuid;
            ZoneGuid = zoneGuid;
            WaveControlledSpawnerIds = waveControlledSpawnerIds ?? Array.Empty<long>();
            BossBattleType = bossBattleType;
            CreateAiCoordinator = createAiCoordinator;
            AiCoordinatorGuid = aiCoordinatorGuid;
            HasWorldEventDefeatFlag = hasWorldEventDefeatFlag;
        }
    }

    // Pure policy and verified QDB catalog for Fifth Trial (BossHorde 7-boss gauntlet).
    public static class FifthTrialPolicy
    {
        public const long FifthStepGuid = 3825727827981067185L;         // crucibleUpgradeQuestStep015Unlock5thTrial
        public const long FifthPlaylistGuid = 639508639263583194L;      // infiniteDungeonFifthStatuePlaylist
        public const int PlaylistTypeBossHorde = 4;                     // InfiniteDungeonPlaylistType.BossHorde
        public const long SpawnPointGuid = 2549585260140881523L;        // infiniteDungeonFifthStatue
        public const long BossFloorGuid = 402881206395237272L;          // infiniteDungeonBossCFloorData
        public const long BossRushHordeNuggetGuid = 2897888390641530768L; // bossRushHordeMode
        public const long RuleDirectorStrategyGuid = 4034344311648029567L; // infiniteDungeonBossHordePlaylistRuleDirector
        public const long WaveSpawnerDataGuid = 1195405724303513231L;   // enemyWaveSpawner
        public const int WaveSpawnerInstanceGuid = -844033377;
        public const int ExpectedPlaylistEntries = 2;                   // Entry 0: BossC+bossRushHordeMode, Entry 1: Reward
        public const int ExpectedBossCount = 7;
        public const string BowlName = "fifthStatueBowlInteraction";

        // Executioner (Broken Vow) inside bossRushHordeMode uses its own zone & spawner IDs.
        public const int ExecutionerZoneGuid = 816849203;
        public const long ExecutionerStrategyGuid = 3131818742681019273L;
        public const long ExecutionerSpawnerPureId = -1332609726L;

        public static readonly BossHordeDirectorSpec[] BossDirectors =
        {
            new BossHordeDirectorSpec(0, "Warrick", 2562736345107370239L, 502619952, new[] { 927973855L }, 10, true, 3137259840216040318L, false),
            new BossHordeDirectorSpec(1, "BloatedWarrick", 2667627714479226529L, 1979326894, new[] { 1880105297L }, 11, false, 0L, false),
            new BossHordeDirectorSpec(2, "Darak", 1603136790074942115L, 1599280162, new[] { 1458977727L }, 20, false, 0L, false),
            new BossHordeDirectorSpec(3, "PlaguedDarak", 802349410240378297L, -271628051, new[] { -1847897010L }, 21, false, 0L, false),
            new BossHordeDirectorSpec(4, "RivenTwins", 802527452463682683L, -269318239, new[] { 1932237874L }, 40, false, 0L, false),
            new BossHordeDirectorSpec(5, "SpiderHorse", 752558447995206197L, -637732074, new[] { 310505964L, -1725366558L }, 80, true, 0L, false),
            new BossHordeDirectorSpec(6, "Executioner", ExecutionerStrategyGuid, ExecutionerZoneGuid, new[] { ExecutionerSpawnerPureId }, 0, false, 0L, true),
        };

        private static readonly Dictionary<long, BossHordeDirectorSpec> ByStrategyGuid = BuildMap();

        private static Dictionary<long, BossHordeDirectorSpec> BuildMap()
        {
            var map = new Dictionary<long, BossHordeDirectorSpec>(BossDirectors.Length);
            foreach (var spec in BossDirectors) map.Add(spec.StrategyGuid, spec);
            return map;
        }

        public static bool IsBossHordePlaylist(long playlistGuid) => playlistGuid == FifthPlaylistGuid;

        public static bool TryGetBossDirector(long strategyGuid, out BossHordeDirectorSpec spec) =>
            ByStrategyGuid.TryGetValue(strategyGuid, out spec);

        public static bool ShouldBypassDefeatedCheck(bool enabled, bool runInProgress, long sourcePlaylistGuid, long strategyGuid) =>
            enabled && runInProgress && sourcePlaylistGuid == FifthPlaylistGuid && ByStrategyGuid.ContainsKey(strategyGuid);

        public static bool ShouldMarkBossHordeFloorFinished(
            bool isVerified,
            bool directorActive,
            long sourcePlaylistGuid,
            int clearedWaves,
            int totalExpectedWaves,
            bool alreadyFinished) =>
            isVerified && directorActive && sourcePlaylistGuid == FifthPlaylistGuid &&
            totalExpectedWaves > 0 && clearedWaves >= totalExpectedWaves && !alreadyFinished;

        public static bool ValidateShippedPlaylist(
            long guid,
            int playlistType,
            long spawnPointGuid,
            int entryCount,
            bool entry0Randomized,
            long entry0SpecificFloorGuid,
            long entry0NuggetGuid,
            bool entry1Randomized,
            int entry1FloorType)
        {
            return guid == FifthPlaylistGuid &&
                   playlistType == PlaylistTypeBossHorde &&
                   spawnPointGuid == SpawnPointGuid &&
                   entryCount == ExpectedPlaylistEntries &&
                   !entry0Randomized &&
                   entry0SpecificFloorGuid == BossFloorGuid &&
                   entry0NuggetGuid == BossRushHordeNuggetGuid &&
                   entry1Randomized &&
                   entry1FloorType == 4;
        }
    }
}
