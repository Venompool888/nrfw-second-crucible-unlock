using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    internal static class BrokenVowCompletePolicy
    {
        // Complete unwired Executioner MeleeAttackDataAsset GUIDs (verified anim=1 sfx=1 in executionerView.prefab).
        internal const long LongRunAttackGuid = 4563117661485742593L;
        internal const long DelayedAttackGuid = 2294345007310591006L;
        internal const long DelayedAttackFollowUpGuid = 2666073185661359839L;
        internal const long SpinAttackForwardGuid = 2702866998025171281L;
        internal const long Phase2TauntGuid = 4087200344671401577L;

        // Existing Executioner actions referenced during repair or template cloning.
        internal const long TeleportCloseGuid = 4597338954147180425L;
        internal const long ShieldAttachGuid = 1414437477950141257L;
        internal const long RetimedShieldAttackGuid = 3829517081734753781L;
        internal const long RetimedShieldAttackBFastGuid = 2859738156547399843L;
        internal const long RetimedSwordComboAttackGuid = 1458274227079559522L;
        internal const long TwoHandSwordComboGuid = 1851217976357050247L;

        // Complete unwired Bulwark Shield MeleeAttackDataAsset GUIDs (verified anim=1 col=1 trl=1 in executionerShieldView.prefab).
        internal const long ShieldLeftAttackGuid = 615924519758048874L;
        internal const long ShieldRightAttackGuid = 4178070837463008124L;
        internal const long ShieldTwoHandAttackGuid = 4185956410009246814L;

        // AI condition types & packed shield states.
        internal const int CondAngle = 100;
        internal const int CondDistance = 200;
        internal const int CondHealthFrac = 400;
        internal const int CondTargetPlayerIsHealing = 710;
        internal const int CondExecutionerShieldState = 920;

        internal const int ShieldStateAttached = 0;
        internal const int ShieldStateDetached = 1;
        internal const int ShieldStateDetachedAlive = 2;
        internal const int ShieldStateDetachedDead = 3;

        // Fixed-point constants (Q16.16: 1.0 = 65536).
        internal const long Phase2HealthThresholdRaw = 39321L;   // 0.60
        internal const long HealingPunishWeightRaw = 262144L;   // 4.0
        internal const long Phase2TauntCooldownRaw = 65470464L; // 999.0s -> once per fight
        internal const long Phase2TauntWeightRaw = 655360L;     // 10.0 -> immediate priority upon Phase 2
        internal const int RangedRetaliationMinHits = 5;
        internal const long RangedRetaliationMaxDistRaw = 983040L; // 15.0m
        internal const int CooldownFlagRangedRetaliation = 4;

        internal static void Commit(List<(Action Apply, Action Undo)> edits)
        {
            int applied = 0;
            try
            {
                for (; applied < edits.Count; ++applied) edits[applied].Apply();
            }
            catch
            {
                for (int i = applied - 1; i >= 0; --i) edits[i].Undo();
                throw;
            }
        }

        internal static int PackShieldState(int state) => (state & 0xFF) << 24;

        internal static bool IsPhase2TauntOncePerFight(long cooldownRaw, long weightRaw) =>
            cooldownRaw >= Phase2TauntCooldownRaw && weightRaw >= Phase2TauntWeightRaw;
    }
}
