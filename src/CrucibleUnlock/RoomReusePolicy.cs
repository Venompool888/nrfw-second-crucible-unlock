namespace CrucibleUnlock
{
    // Pure scope/identity decisions. No game types or persistent data are involved.
    internal static class RoomReusePolicy
    {
        // Native IsDirectorActive#52958 accepts Locked=0 and Open=2. The enum name
        // Locked does not mean an engaged run has stopped (see live-first-run.md).
        public static bool IsNativeActiveState(int dungeonState) => dungeonState == 0 || dungeonState == 2;

        // CompletedFloors can lag the teleport (T-048); neither the shared chunk nor
        // StateEntity/RunStart identifies which duplicate entry was last selected.
        public static bool CanUseCallbackFloor(bool? offline) => offline == true;

        public static bool ShouldMaintainEntry(int cachedIndex, int nativeCurrentIndex, bool playerInActiveRun) =>
            playerInActiveRun && cachedIndex >= 0 && cachedIndex == nativeCurrentIndex;

        // chunks[i] is the generated playlist entry i's chunk; entries past index are never read.
        // Native UpdateStreaming#53017 starts at CompletedFloors-1 (+1 when playlist[0] is an
        // entrance floor) and gives each bucket the FIRST entry from there on that uses its chunk.
        // So any earlier entry with this chunk can win, not only the directly previous one. In an
        // online run the floor just cleared was not yet counted when the next teleport streamed,
        // so the window for floor 6 began at floor 4 and plagued Darak replaced the Riven Twins
        // behind the checkpoint, whose own chunk differs (T-048).
        public static int SelectEntry(bool verified, bool active, long playlist, int index, long[] chunks)
        {
            if (!verified || !active || playlist != TrialRepairPolicy.PlaylistGuid || chunks == null ||
                index <= 0 || index >= chunks.Length) return -1;
            long selectedChunk = chunks[index];
            if (selectedChunk == 0) return -1;
            for (int i = 0; i < index; ++i)
                if (chunks[i] == selectedChunk) return index;
            return -1;
        }

        public static int SelectNugget(long bucket, long[] candidateBuckets)
        {
            if (bucket == 0 || candidateBuckets == null) return -1;
            int found = -1;
            for (int i = 0; i < candidateBuckets.Length; ++i)
            {
                if (candidateBuckets[i] != bucket) continue;
                if (found >= 0) return -1; // Ambiguous generated content must not be guessed.
                found = i;
            }
            return found;
        }

        public static bool ShouldRebind(bool repeatedRoom, bool integratedAndReady,
            ulong boundEntity, int boundIntegration, ulong currentEntity, int currentIntegration)
        {
            if (!repeatedRoom || !integratedAndReady || currentEntity == 0 || currentIntegration < 0) return false;
            // A still-unresolved state on the correct entity belongs to native ResolveCurrentFloorIntegrationId.
            return boundEntity != currentEntity || (boundIntegration >= 0 && boundIntegration != currentIntegration);
        }
    }
}
