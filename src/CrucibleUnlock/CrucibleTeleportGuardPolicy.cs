using System;

namespace CrucibleUnlock
{
    /// <summary>
    /// Pure managed policy deciding when Crucible floor-transition protection applies
    /// (early LockPlayer + suppressing environmental InstaKill during InfiniteDungeonDirector teleports).
    /// Zero game/Unity/Il2Cpp references so RuntimePolicyTests executes it directly.
    /// </summary>
    public static class CrucibleTeleportGuardPolicy
    {
        public const string CrucibleDirectorInstigator = "InfiniteDungeonDirector";
        public const int LockHeroForTeleportFlag = 0x4;
        public const int TeleportStateComplete = 0x80;
        public const int TeleportStateAborted = 0x200;
        public const int DamageFlagInstaKill = 0x8000;
        public const int DamageResponseTypeIgnored = 1;
        // AnonymousProxyTypeFlags: Fall (0x2) | Environment (0x4) | Drown (0x8) | KillZone (0x100000)
        public const int EnvironmentalAnonymousMask = 0x2 | 0x4 | 0x8 | 0x100000;
        public const long ThirdTrialPrivatePlaylistGuid = -611686018427287904L;

        public static bool IsEligibleScope(bool crucibleInProgress, long sourcePlaylistGuid, bool? isOffline)
        {
            if (!crucibleInProgress || isOffline == null)
                return false;
            if (isOffline.Value)
                return true;
            // Online determinism boundary: only guard mod-private playlists where all peers are
            // already content-gated to run the same CrucibleUnlock build.
            return FourthTrialPolicy.IsPrivateGuid(sourcePlaylistGuid) ||
                   sourcePlaylistGuid == ThirdTrialPrivatePlaylistGuid;
        }

        public static bool IsActiveCrucibleDirectorTeleport(
            bool exists,
            string instigator,
            int teleportState,
            long teleportStartTimeTicks,
            long currentClockTicks)
        {
            if (!exists)
                return false;
            if (!string.Equals(instigator, CrucibleDirectorInstigator, StringComparison.Ordinal))
                return false;
            if ((teleportState & (TeleportStateAborted | TeleportStateComplete)) != 0)
                return false;
            return teleportStartTimeTicks <= 0 || teleportStartTimeTicks <= currentClockTicks;
        }

        public static bool ShouldEarlyLockHero(bool eligibleScope, bool activeCrucibleTeleport, int heroDebugFlags) =>
            eligibleScope && activeCrucibleTeleport && (heroDebugFlags & LockHeroForTeleportFlag) == 0;

        public static bool IsEnvironmentalInstaKill(int damageFlags, int availableProxySlotIndex, int anonymousProxyFlags) =>
            (damageFlags & DamageFlagInstaKill) != 0 &&
            availableProxySlotIndex == 0 &&
            (anonymousProxyFlags & EnvironmentalAnonymousMask) != 0 &&
            (anonymousProxyFlags & ~EnvironmentalAnonymousMask) == 0;

        public static bool ShouldIgnoreTeleportDamage(
            bool eligibleScope,
            bool activeCrucibleTeleport,
            bool isHero,
            int damageFlags,
            int availableProxySlotIndex,
            int anonymousProxyFlags) =>
            eligibleScope &&
            activeCrucibleTeleport &&
            isHero &&
            IsEnvironmentalInstaKill(damageFlags, availableProxySlotIndex, anonymousProxyFlags);
    }
}
