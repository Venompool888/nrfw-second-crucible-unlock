using System;
using CrucibleUnlock;

internal static class CrucibleTeleportGuardPolicyTests
{
    public static void Run()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            if (!condition) throw new Exception("FAIL: " + message);
            checks++;
        }

        // Scope tests
        Check(CrucibleTeleportGuardPolicy.IsEligibleScope(true, TrialRepairPolicy.PlaylistGuid, true),
            "offline vanilla Crucible playlist is eligible");
        Check(CrucibleTeleportGuardPolicy.IsEligibleScope(true, FourthTrialPolicy.PrivatePlaylistGuid, true),
            "offline fourth trial private playlist is eligible");
        Check(CrucibleTeleportGuardPolicy.IsEligibleScope(true, FourthTrialPolicy.PrivatePlaylistGuid, false),
            "online fourth trial private playlist is eligible (all peers content-gated)");
        Check(CrucibleTeleportGuardPolicy.IsEligibleScope(true, CrucibleTeleportGuardPolicy.ThirdTrialPrivatePlaylistGuid, false),
            "online third trial private playlist is eligible (all peers content-gated)");
        Check(!CrucibleTeleportGuardPolicy.IsEligibleScope(true, TrialRepairPolicy.PlaylistGuid, false),
            "online vanilla playlist fails closed to avoid peer desync");
        Check(!CrucibleTeleportGuardPolicy.IsEligibleScope(true, 12345L, false),
            "online unknown playlist fails closed");
        Check(!CrucibleTeleportGuardPolicy.IsEligibleScope(false, FourthTrialPolicy.PrivatePlaylistGuid, true),
            "non-Crucible run is excluded");
        Check(!CrucibleTeleportGuardPolicy.IsEligibleScope(true, FourthTrialPolicy.PrivatePlaylistGuid, null),
            "unknown offline/online state fails closed");

        // Active teleport tests
        Check(CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                true, CrucibleTeleportGuardPolicy.CrucibleDirectorInstigator, 0, 0, 1000),
            "NotEvaluated immediate director teleport is active");
        Check(CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                true, CrucibleTeleportGuardPolicy.CrucibleDirectorInstigator, 0x06, 500, 1000),
            "in-progress director teleport is active once start time reached");
        Check(!CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                false, CrucibleTeleportGuardPolicy.CrucibleDirectorInstigator, 0, 0, 1000),
            "missing teleport entity is inactive");
        Check(!CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                true, "ForcedRespawnTeleportation", 0, 0, 1000),
            "other instigator is excluded");
        Check(!CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                true, CrucibleTeleportGuardPolicy.CrucibleDirectorInstigator, CrucibleTeleportGuardPolicy.TeleportStateAborted, 0, 1000),
            "aborted teleport is inactive");
        Check(!CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                true, CrucibleTeleportGuardPolicy.CrucibleDirectorInstigator, CrucibleTeleportGuardPolicy.TeleportStateComplete, 0, 1000),
            "complete teleport is inactive");
        Check(!CrucibleTeleportGuardPolicy.IsActiveCrucibleDirectorTeleport(
                true, CrucibleTeleportGuardPolicy.CrucibleDirectorInstigator, 0, 2000, 1000),
            "future delayed teleport is not yet active");

        // Early lock tests
        Check(CrucibleTeleportGuardPolicy.ShouldEarlyLockHero(true, true, 0),
            "unlocked hero in eligible active director teleport should be locked early");
        Check(!CrucibleTeleportGuardPolicy.ShouldEarlyLockHero(true, true, CrucibleTeleportGuardPolicy.LockHeroForTeleportFlag),
            "already-locked hero needs no duplicate lock");
        Check(!CrucibleTeleportGuardPolicy.ShouldEarlyLockHero(false, true, 0),
            "ineligible scope must not lock hero");
        Check(!CrucibleTeleportGuardPolicy.ShouldEarlyLockHero(true, false, 0),
            "inactive teleport must not lock hero");

        // Environmental InstaKill classification tests
        foreach (int envFlag in new[] { 0x2, 0x4, 0x8, 0x100000, 0x4 | 0x100000 })
        {
            Check(CrucibleTeleportGuardPolicy.IsEnvironmentalInstaKill(
                    CrucibleTeleportGuardPolicy.DamageFlagInstaKill | 0x40 | 0x100, 0, envFlag),
                "environmental InstaKill bitmask recognized for 0x" + envFlag.ToString("X"));
        }
        Check(!CrucibleTeleportGuardPolicy.IsEnvironmentalInstaKill(0x40 | 0x100, 0, 0x4),
            "non-InstaKill environmental damage is not matched");
        Check(!CrucibleTeleportGuardPolicy.IsEnvironmentalInstaKill(
                CrucibleTeleportGuardPolicy.DamageFlagInstaKill, 1, 0x4),
            "damage with registered proxy entity is excluded");
        Check(!CrucibleTeleportGuardPolicy.IsEnvironmentalInstaKill(
                CrucibleTeleportGuardPolicy.DamageFlagInstaKill, 0, 0),
            "InstaKill with zero anonymous proxy flags is excluded");
        Check(!CrucibleTeleportGuardPolicy.IsEnvironmentalInstaKill(
                CrucibleTeleportGuardPolicy.DamageFlagInstaKill, 0, 0x10),
            "StatusEffect-only InstaKill is excluded");
        Check(!CrucibleTeleportGuardPolicy.IsEnvironmentalInstaKill(
                CrucibleTeleportGuardPolicy.DamageFlagInstaKill, 0, 0x4 | 0x8000),
            "mixed environmental + Debug InstaKill is excluded");

        // End-to-end Ignore damage decision tests
        Check(CrucibleTeleportGuardPolicy.ShouldIgnoreTeleportDamage(
                true, true, true, CrucibleTeleportGuardPolicy.DamageFlagInstaKill | 0x140, 0, 0x4),
            "SceneBounds/Environment InstaKill against hero during active director teleport is ignored");
        Check(!CrucibleTeleportGuardPolicy.ShouldIgnoreTeleportDamage(
                true, true, false, CrucibleTeleportGuardPolicy.DamageFlagInstaKill | 0x140, 0, 0x4),
            "non-hero entity is not protected");
        Check(!CrucibleTeleportGuardPolicy.ShouldIgnoreTeleportDamage(
                true, false, true, CrucibleTeleportGuardPolicy.DamageFlagInstaKill | 0x140, 0, 0x4),
            "hero outside active teleport is not protected");
        Check(!CrucibleTeleportGuardPolicy.ShouldIgnoreTeleportDamage(
                false, true, true, CrucibleTeleportGuardPolicy.DamageFlagInstaKill | 0x140, 0, 0x4),
            "ineligible scope does not ignore damage");

        Console.WriteLine("PASS: " + checks + " crucible teleport guard policy checks.");
    }
}
