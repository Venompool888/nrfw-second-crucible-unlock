namespace CrucibleUnlock
{
    // Pure decision policy for activating the hidden Crucible room infiniteDungeonArenaF1.
    // Shipped QDB defines FloorType=0 (Unknown), which InfiniteDungeonDirector.UpdateGenerating
    // skips; changing runtime FloorType to 2 (Arena) restores it to the random Arena pool.
    public static class ArenaF1Policy
    {
        public const long ArenaF1FloorGuid = 663449030134706965L;
        public const long ArenaF1ChunkGuid = 3454735318992049800L;
        public const long ArenaF1SpawnPointGuid = 346689701355264218L;
        public const long MoreFireballsNuggetGuid = 3193603060571421357L;

        public const int FloorTypeUnknown = 0;
        public const int FloorTypeArena = 2;

        public static bool ShouldPatchFloorType(bool enabled, long floorGuid, int currentFloorType) =>
            enabled && floorGuid == ArenaF1FloorGuid && currentFloorType == FloorTypeUnknown;

        public static bool IsActivated(long floorGuid, int currentFloorType) =>
            floorGuid == ArenaF1FloorGuid && currentFloorType == FloorTypeArena;
    }
}
