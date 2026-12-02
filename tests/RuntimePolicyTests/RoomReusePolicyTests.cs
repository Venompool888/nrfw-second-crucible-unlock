using System;
using CrucibleUnlock;

internal static class RoomReusePolicyTests
{
    public static void Run()
    {
        int checks = 0;
        void Check(bool value, string label) { if (!value) throw new Exception("FAIL: " + label); ++checks; }
        long source = TrialRepairPolicy.PlaylistGuid;
        Check(RoomReusePolicy.IsNativeActiveState(0), "active run may retain native Locked state");
        Check(!RoomReusePolicy.IsNativeActiveState(1), "Generating is not active");
        Check(RoomReusePolicy.IsNativeActiveState(2), "Open is active");
        Check(!RoomReusePolicy.IsNativeActiveState(3), "Resetting is not active");
        Check(!RoomReusePolicy.IsNativeActiveState(4), "Finished is not active");
        Check(!RoomReusePolicy.IsNativeActiveState(-1), "unknown state is not active");
        Check(RoomReusePolicy.ShouldMaintainEntry(2, 2, true), "current active second room keeps its payload");
        Check(!RoomReusePolicy.ShouldMaintainEntry(3, 1, true), "restart cannot reuse cached floor three for native floor one");
        Check(!RoomReusePolicy.ShouldMaintainEntry(2, 3, true), "next transition cannot reapply previous floor payload");
        Check(!RoomReusePolicy.ShouldMaintainEntry(3, 3, false), "return to entrance cannot maintain old room payload");
        Check(!RoomReusePolicy.ShouldMaintainEntry(-1, -1, true), "unbound index cannot maintain payload");
        Check(RoomReusePolicy.CanUseCallbackFloor(true), "offline keeps its callback floor");
        Check(!RoomReusePolicy.CanUseCallbackFloor(false) && !RoomReusePolicy.CanUseCallbackFloor(null),
            "online/unknown cannot use callback history for maintenance or rebinding");
        long[] rooms = { 10, 20, 20, 20, 20, 20, 20, 20, 30, 40 };
        long[] bossNuggets = { 0, 111, 222, 333, 444, 555, 666, 777, 0, 0 };
        for (int index = 2; index <= 7; ++index)
        {
            int selected = RoomReusePolicy.SelectEntry(true, true, source, index, rooms);
            Check(selected == index && bossNuggets[selected] != bossNuggets[index - 1], "reused BossC selects its own generated entry " + index);
        }
        // Shipped generated order (T-048): entrance, Warrick, bloated Warrick, Darak, plagued Darak,
        // checkpoint, Riven Twins, Spider Horse, Executioner, reward. Every Boss shares BossC.
        const long entrance = 10, bossC = 2924819513664309194L, checkpoint = 1876837536870301407L, reward = 4357950812996533142L;
        long[] shipped = { entrance, bossC, bossC, bossC, bossC, checkpoint, bossC, bossC, bossC, reward };
        Check(RoomReusePolicy.SelectEntry(true, true, source, 6, shipped) == 6,
            "Riven Twins after the checkpoint keep their own entry although floor 4 used BossC (native window may start there)");
        for (int index = 2; index <= 8; ++index)
            if (index != 5)
                Check(RoomReusePolicy.SelectEntry(true, true, source, index, shipped) == index, "shipped BossC floor " + index + " maintained");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 1, shipped) == -1, "first Boss is the first BossC entry; native path");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 5, shipped) == -1, "checkpoint chunk is unique; native path");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 9, shipped) == -1, "reward chunk is unique; native path");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 1, rooms) == -1, "first boss uses normal different-chunk path");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 8, rooms) == -1, "reward room uses native path");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 10, rooms) == -1, "completed run cannot index beyond list");
        Check(RoomReusePolicy.SelectEntry(true, true, source, -1, rooms) == -1, "entrance/exit index rejected");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 0, rooms) == -1, "entrance itself is never maintained");
        Check(RoomReusePolicy.SelectEntry(false, true, source, 2, rooms) == -1, "prediction frame unchanged");
        Check(RoomReusePolicy.SelectEntry(true, false, source, 2, rooms) == -1, "inactive run unchanged");
        Check(RoomReusePolicy.SelectEntry(true, true, source + 1, 2, rooms) == -1, "other playlists unchanged");
        Check(RoomReusePolicy.SelectEntry(true, true, FourthTrialPolicy.PrivatePlaylistGuid, 1, new long[] { entrance, bossC, reward }) == -1,
            "fourth-trial private playlist keeps native streaming");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 2, new long[] { 10, 0, 0 }) == -1, "missing chunks rejected");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 2, null) == -1, "missing playlist rejected");
        Check(RoomReusePolicy.SelectEntry(true, true, source, 3, new long[] { 10, 20, 30, 40 }) == -1, "all-unique playlist untouched");
        Check(RoomReusePolicy.SelectNugget(50, new long[] { 60, 50, 70 }) == 1, "nugget chosen by resolved bucket, not list position");
        Check(RoomReusePolicy.SelectNugget(50, new long[] { 60, 70 }) == -1, "missing bucket content untouched");
        Check(RoomReusePolicy.SelectNugget(50, new long[] { 50, 50 }) == -1, "ambiguous bucket content untouched");
        Check(RoomReusePolicy.SelectNugget(0, new long[] { 0 }) == -1, "unresolved bucket rejected");

        // Regression sequence: old ID 9 survives floor-start, then actual reintegration completes with ID 10.
        Check(!RoomReusePolicy.ShouldRebind(true, false, 100, 9, 100, 9), "pending old integration does not reset state");
        Check(!RoomReusePolicy.ShouldRebind(true, false, 100, 9, 100, 10), "new ID must be integrated before rebinding");
        Check(RoomReusePolicy.ShouldRebind(true, true, 100, 9, 100, 10), "same streaming entity with new integration must rebind");
        Check(!RoomReusePolicy.ShouldRebind(true, true, 100, 10, 100, 10), "stable combat updates preserve peak count and clear timer");
        Check(!RoomReusePolicy.ShouldRebind(true, true, 100, -1, 100, 10), "native first resolution is not reset every frame");
        Check(RoomReusePolicy.ShouldRebind(true, true, 100, 10, 101, 10), "new streaming entity requires binding even with same ID");
        Check(!RoomReusePolicy.ShouldRebind(false, true, 100, 9, 100, 10), "unrelated room cannot be reset");
        Check(!RoomReusePolicy.ShouldRebind(true, true, 100, 9, 0, 10), "missing node cannot be bound");
        Check(!RoomReusePolicy.ShouldRebind(true, true, 100, 9, 100, -1), "unresolved integration cannot be bound");
        Console.WriteLine("PASS: " + checks + " room reuse selection/integration sequence checks; no game assemblies executed.");
    }
}
