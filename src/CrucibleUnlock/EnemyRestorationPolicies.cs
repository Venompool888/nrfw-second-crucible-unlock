using System;

namespace CrucibleUnlock
{
    public static class EnemyRestorationWeaponAudioRepairPolicy
    {
        public static bool NeedsSoundHostRepair(string profileKey) =>
            string.Equals(profileKey, "dead_tide_bruiser", StringComparison.Ordinal) ||
            string.Equals(profileKey, "inquisitor_double_daggers", StringComparison.Ordinal);
    }

    public static class EnemyRestorationFireVfxPolicy
    {
        public const string TargetProfileKey = "inquisitor_bruiser";
        public const long FlameThrowerActionGuid = 3694783277633261383L;
        public const ulong FireCascadePrefabData1 = 14683087220825853077UL;
        public const ulong FireCascadePrefabData2 = 1645923972721118635UL;
        public const float WindowStartSeconds = 1.6f;
        public const float WindowEndSeconds = 7.2f;

        public static bool ShouldBeActive(long currentActionGuid, float actionViewTime) =>
            currentActionGuid == FlameThrowerActionGuid &&
            actionViewTime >= WindowStartSeconds &&
            actionViewTime <= WindowEndSeconds;
    }
}
