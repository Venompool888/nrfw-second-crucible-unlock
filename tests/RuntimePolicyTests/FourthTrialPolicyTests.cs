using System;
using CrucibleUnlock;

internal static class FourthTrialPolicyTests
{
    internal static void Run()
    {
        if (!FourthTrialPolicy.IsPrivateGuid(FourthTrialPolicy.PrivatePlaylistGuid) ||
            FourthTrialPolicy.IsPrivateGuid(FourthTrialPolicy.OriginalPlaylistGuid) ||
            FourthTrialPolicy.PrivatePlaylistGuid == -611686018427287904L)
            throw new Exception("Fourth trial private GUID invalid or collides with third trial.");

        if (!FourthTrialPolicy.IsBossRushPlaylist(TrialRepairPolicy.PlaylistGuid) ||
            !FourthTrialPolicy.IsBossRushPlaylist(FourthTrialPolicy.PrivatePlaylistGuid) ||
            FourthTrialPolicy.IsBossRushPlaylist(FourthTrialPolicy.OriginalPlaylistGuid) ||
            FourthTrialPolicy.IsBossRushPlaylist(-611686018427287904L))
            throw new Exception("Fourth trial BossRush playlist matching mismatch.");

        if (!TrialRepairPolicy.ShouldSetFloor(true, true, FourthTrialPolicy.PrivatePlaylistGuid, 0, 2) ||
            !TrialRepairPolicy.ShouldSetFloor(true, true, FourthTrialPolicy.PrivatePlaylistGuid, 1, 2) ||
            TrialRepairPolicy.ShouldSetFloor(true, true, FourthTrialPolicy.PrivatePlaylistGuid, 2, 2))
            throw new Exception("TrialRepairPolicy fourth trial floor check mismatch.");

        if (!BossTraceDropPolicy.ShouldOverride(true, FourthTrialPolicy.PrivatePlaylistGuid, 0, true, offline: true) ||
            BossTraceDropPolicy.ShouldOverride(true, FourthTrialPolicy.PrivatePlaylistGuid, 0, false, offline: true))
            throw new Exception("BossTraceDropPolicy fourth trial check mismatch.");

        if (!EchoCapPolicy.ShouldRaise(true, FourthTrialPolicy.PrivatePlaylistGuid, EchoCapPolicy.NativeDefault) ||
            EchoCapPolicy.ShouldRaise(true, FourthTrialPolicy.OriginalPlaylistGuid, EchoCapPolicy.NativeDefault))
            throw new Exception("EchoCapPolicy fourth trial check mismatch.");

        long a = TrialRepairPolicy.OfferingGuid, b = RitualViewPolicy.BowlDataGuid;
        if (!RitualViewPolicy.ShouldCreateFourth(a, b, FourthTrialPolicy.BowlName, true, true, 1, true, true) ||
            RitualViewPolicy.ShouldCreateFourth(a, b, FourthTrialPolicy.BowlName, true, true, 1, true, false) ||
            RitualViewPolicy.ShouldCreateFourth(a, b, "secondStatueBowlInteraction", true, true, 1, true, true) ||
            RitualViewPolicy.ShouldCreate(a, b, FourthTrialPolicy.BowlName, true, true, 1, true))
            throw new Exception("RitualViewPolicy fourth bowl isolation check failed.");

        Console.WriteLine("PASS: Fourth trial private GUID, BossRush shared policies, and fourth ritual bowl checks.");
    }
}
