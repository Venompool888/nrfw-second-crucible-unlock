using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    internal static class EnemyRestorationActionRepairPolicy
    {
        internal const long BrokenZeroDamageModifierRaw = -65536L;
        internal const int PhysicalDamageSchoolRaw = 9;
        internal const long SwordParryReactionGuid = 2122162585542657617L;
        internal const long SwordBlockedReactionGuid = 1496781608746759672L;

        // Verified 0 vanilla enemy users in public QDB (22928553):
        // exclusive unreleased moveset of inquisitorDoubleDaggersData (1552071003108639402).
        internal static readonly long[] DoubleDaggerActionGuids =
        {
            3548685890365005742L, // enemyDoubleDaggersMultiSlashData
            3329230381883378222L, // enemyDoubleDaggersMultiSlashFollowUpData
            3028896619578701626L, // enemyDoubleDaggersJumpSlashData
            1959855312186892141L, // enemyDoubleDaggersJumpSlashFollowUpData
            3543228007275867436L, // enemyDoubleDaggers360Data
            3173221182493468152L, // enemyDoubleDaggersRollBackData
            1762463884380994561L, // enemyDoubleDaggersBackAttackData
            3132379987075957705L, // enemyDoubleDaggersJumpForwardData
            3538846890349035868L, // enemyDoubleDaggersTauntData
            511527139332690776L,  // enemyDoubleDaggersTauntFollowUpData
            3106015942537870329L, // enemyDoubleDaggersSpecial360Data
            3351083191867551690L, // enemyDoubleDaggersSpecialThrowData
        };

        // Verified 0 vanilla enemy users in public QDB (22928553):
        // exclusive unreleased moveset of inquisitorStaffData (1394824603177888154).
        internal static readonly long[] StaffActionGuids =
        {
            3356984145834573191L, // enemyStaffMagicProjectileData
            1551878732143769872L, // enemyStaffMagicBoomData
            1869440178793326423L, // enemyStaffAttackMultiHitData
            4358577894515193517L, // enemyStaffDodgeAndAttackData
            4536215528725459578L, // enemyStaffAttackAData
            276077059702575896L,  // enemyStaffBackstabProtectionData
            1066674321702171865L, // enemyStaffDodgeBackData
            2593517052360464521L, // enemyStaffTeleportData
            1980494871944493826L, // enemyStaffMagicMultipleProjectilesData
            231513580776679527L,  // enemyStaffMagicAOEData
        };

        // Shipped WorldLUT-verified fire entities replacing 3 deleted inquisitor_staff spawn targets.
        internal static readonly long[] StaffReplacementEntityGuids =
        {
            2264231442976667368L, // fireballMageGirlProjectileData
            4378538294066780787L, // fireBurstCascadeData
            2396034504303850539L, // inquisitorFireDamageOverTimeCascadeData
        };

        private static readonly HashSet<long> DoubleDaggerActionSet = new HashSet<long>(DoubleDaggerActionGuids);

        internal static bool NeedsZeroDamageRepair(long actionGuid, long compoundingRaw, int damageSchool)
        {
            return DoubleDaggerActionSet.Contains(actionGuid) &&
                (compoundingRaw <= BrokenZeroDamageModifierRaw || damageSchool == 0);
        }

        internal static bool TryMapStaffSpawnEntity(long sourceGuid, out long replacementGuid)
        {
            switch (sourceGuid)
            {
                case 1517195206467649175L:
                    replacementGuid = 2264231442976667368L; // fireballMageGirlProjectileData
                    return true;
                case 1216095536748647184L:
                    replacementGuid = 4378538294066780787L; // fireBurstCascadeData
                    return true;
                case 3691129084533141998L:
                    replacementGuid = 2396034504303850539L; // inquisitorFireDamageOverTimeCascadeData
                    return true;
                default:
                    replacementGuid = 0L;
                    return false;
            }
        }

        internal static bool TryResolveReactionTemplate(long requestedActionGuid, out long templateGuid)
        {
            switch (requestedActionGuid)
            {
                case SwordParryReactionGuid:
                case 1270755729702382302L: // enemyKnifeParryReactionData
                case 4012230656336904338L: // enemyRapierParriedReactionData
                case 2167118018878239289L: // enemyHalberdParriedReactionData
                    templateGuid = SwordParryReactionGuid;
                    return true;
                case SwordBlockedReactionGuid:
                case 3097876857612476600L: // enemyKnifeBlockedAttackHitReaction
                case 3179814013655028468L: // enemyRapierBlockedReactionData
                case 2092594356886952694L: // enemyHalberdBlockedReactionData
                    templateGuid = SwordBlockedReactionGuid;
                    return true;
                default:
                    templateGuid = 0L;
                    return false;
            }
        }
    }
}
