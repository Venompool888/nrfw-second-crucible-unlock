using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleUnlock
{
    // Repairs exclusive unreleased action defects once per simulation ResourceManager:
    // - inquisitorDoubleDaggersData (12 exclusive actions): -100% damage multiplier, DamageSchool=None, knife parry/recoil.
    // Never modifies shared vanilla ActionData assets (e.g. enemyKnifeBackAttackData / enemyRapier*).
    // Staff inquisitor spell actions are handled via T-077 cloned ActionData assets in EnemyRestorationNativeBackend.
    internal static class EnemyRestorationActionRepair
    {
        private static readonly HashSet<IntPtr> LoggedManagers = new HashSet<IntPtr>();

        internal static void Apply(Frame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            var manager = frame.Context?.ResourceManager;
            if (manager == null || manager.Pointer == IntPtr.Zero)
                throw new InvalidOperationException("Simulation ResourceManager is unavailable for enemy action repair.");

            // Preflight all reaction targets and double-dagger actions before mutating any action.
            RequireAction(frame, EnemyRestorationActionRepairPolicy.SwordParryReactionGuid, "sword parry reaction");
            RequireAction(frame, EnemyRestorationActionRepairPolicy.SwordBlockedReactionGuid, "sword blocked reaction");

            var doubleDaggerActions = new ActionData[EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids.Length];
            for (int i = 0; i < doubleDaggerActions.Length; i++)
                doubleDaggerActions[i] = RequireAction(frame, EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids[i], "double dagger action");

            int damageRepaired = 0;
            int daggerReactionsUpdated = 0;
            for (int i = 0; i < doubleDaggerActions.Length; i++)
            {
                var action = doubleDaggerActions[i];
                long guid = EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids[i];
                var config = action.DamageConfig ?? throw new InvalidOperationException("Double dagger DamageConfig missing: " + guid);
                var damage = config.Damage;
                if (EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(guid, damage.DamageCompoundingPercentageModifier.RawValue, (int)damage.DamageSchool))
                {
                    damage.DamageCompoundingPercentageModifier = new FP { RawValue = 0 };
                    damage.DamageSchool = (DamageSchool)EnemyRestorationActionRepairPolicy.PhysicalDamageSchoolRaw;
                    config.Damage = damage;
                    ++damageRepaired;
                }
                var verify = config.Damage;
                if (verify.DamageCompoundingPercentageModifier.RawValue != 0 ||
                    (int)verify.DamageSchool != EnemyRestorationActionRepairPolicy.PhysicalDamageSchoolRaw)
                    throw new InvalidOperationException("Double dagger damage repair readback failed: " + guid);

                var melee = action.TryCast<MeleeAttackDataBase>();
                if (melee != null)
                {
                    if (melee.ParriedHitReaction.Id.Value != EnemyRestorationActionRepairPolicy.SwordParryReactionGuid)
                    {
                        melee.ParriedHitReaction = new AssetRefActionData { Id = new AssetGuid { Value = EnemyRestorationActionRepairPolicy.SwordParryReactionGuid } };
                        ++daggerReactionsUpdated;
                    }
                    if (melee.RecoilReaction.Id.Value != EnemyRestorationActionRepairPolicy.SwordBlockedReactionGuid)
                    {
                        melee.RecoilReaction = new AssetRefActionData { Id = new AssetGuid { Value = EnemyRestorationActionRepairPolicy.SwordBlockedReactionGuid } };
                    }
                    if (melee.ParriedHitReaction.Id.Value != EnemyRestorationActionRepairPolicy.SwordParryReactionGuid ||
                        melee.RecoilReaction.Id.Value != EnemyRestorationActionRepairPolicy.SwordBlockedReactionGuid)
                        throw new InvalidOperationException("Double dagger reaction readback failed: " + guid);
                }
            }

            if (LoggedManagers.Add(manager.Pointer))
            {
                TrialRepairLog.Write("[enemy-action-repair] READY manager=" + manager.Pointer +
                    "; doubleDaggerDmgFixed=" + damageRepaired + "/" + doubleDaggerActions.Length +
                    "; doubleDaggerReactions=" + daggerReactionsUpdated);
            }
        }

        private static ActionData RequireAction(Frame frame, long guid, string label)
        {
            var action = frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<ActionData>();
            if (action == null || action.Guid.Value != guid)
                throw new InvalidOperationException("Missing " + label + " ActionData: " + guid);
            return action;
        }
    }
}
