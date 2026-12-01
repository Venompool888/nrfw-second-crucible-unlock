using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace CrucibleUnlock
{
    // Repairs exclusive unreleased action defects once per simulation ResourceManager:
    // - inquisitorDoubleDaggersData (12 exclusive actions): -100% damage multiplier, DamageSchool=None, knife parry/recoil.
    // - inquisitorStaffData (10 exclusive actions): 3 deleted SpawnEntityEvents entity GUIDs, halberd parry ref.
    // Never modifies shared vanilla ActionData assets (e.g. enemyKnifeBackAttackData / enemyRapier*).
    internal static class EnemyRestorationActionRepair
    {
        private static readonly HashSet<IntPtr> LoggedManagers = new HashSet<IntPtr>();

        internal static void Apply(Frame frame)
        {
            if (frame == null) throw new ArgumentNullException(nameof(frame));
            var manager = frame.Context?.ResourceManager;
            if (manager == null || manager.Pointer == IntPtr.Zero)
                throw new InvalidOperationException("Simulation ResourceManager is unavailable for enemy action repair.");

            // Preflight all replacement targets and reaction assets before mutating any action.
            for (int i = 0; i < EnemyRestorationActionRepairPolicy.StaffReplacementEntityGuids.Length; i++)
            {
                long targetGuid = EnemyRestorationActionRepairPolicy.StaffReplacementEntityGuids[i];
                var entity = manager.GetAsset(new AssetGuid { Value = targetGuid })?.TryCast<EntityData>();
                if (entity == null || entity.Guid.Value != targetGuid)
                    throw new InvalidOperationException("Shipped replacement spell EntityData missing: " + targetGuid);
            }
            RequireAction(frame, EnemyRestorationActionRepairPolicy.SwordParryReactionGuid, "sword parry reaction");
            RequireAction(frame, EnemyRestorationActionRepairPolicy.SwordBlockedReactionGuid, "sword blocked reaction");

            var doubleDaggerActions = new ActionData[EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids.Length];
            for (int i = 0; i < doubleDaggerActions.Length; i++)
                doubleDaggerActions[i] = RequireAction(frame, EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids[i], "double dagger action");

            var staffActions = new ActionData[EnemyRestorationActionRepairPolicy.StaffActionGuids.Length];
            for (int i = 0; i < staffActions.Length; i++)
                staffActions[i] = RequireAction(frame, EnemyRestorationActionRepairPolicy.StaffActionGuids[i], "staff action");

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

            int staffSpawnsRepaired = 0;
            int staffReactionsUpdated = 0;
            for (int i = 0; i < staffActions.Length; i++)
            {
                var action = staffActions[i];
                long guid = EnemyRestorationActionRepairPolicy.StaffActionGuids[i];
                var events = action.TimelineData?.SpawnEntityEvents;
                if (events != null)
                {
                    for (int j = 0; j < events.Count; j++)
                    {
                        var ev = events[j];
                        if (ev == null) continue;
                        long currentEntityGuid = ev.entityToSpawn.Id.Value;
                        if (EnemyRestorationActionRepairPolicy.TryMapStaffSpawnEntity(currentEntityGuid, out long replacement))
                        {
                            ev.entityToSpawn = new AssetRefEntityData { Id = new AssetGuid { Value = replacement } };
                            if (ev.entityToSpawn.Id.Value != replacement)
                                throw new InvalidOperationException("Staff spawn entity readback failed: " + guid);
                            ++staffSpawnsRepaired;
                        }
                        long afterGuid = ev.entityToSpawn.Id.Value;
                        if (afterGuid != 0)
                        {
                            var resolved = manager.GetAsset(new AssetGuid { Value = afterGuid })?.TryCast<EntityData>();
                            if (resolved == null)
                                throw new InvalidOperationException("Staff action still references missing SpawnEntity " + afterGuid + " on action " + guid);
                        }
                    }
                }

                var melee = action.TryCast<MeleeAttackDataBase>();
                if (melee != null)
                {
                    if (melee.ParriedHitReaction.Id.Value != EnemyRestorationActionRepairPolicy.SwordParryReactionGuid)
                    {
                        melee.ParriedHitReaction = new AssetRefActionData { Id = new AssetGuid { Value = EnemyRestorationActionRepairPolicy.SwordParryReactionGuid } };
                        ++staffReactionsUpdated;
                    }
                    if (melee.ParriedHitReaction.Id.Value != EnemyRestorationActionRepairPolicy.SwordParryReactionGuid)
                        throw new InvalidOperationException("Staff parry reaction readback failed: " + guid);
                }
            }

            if (LoggedManagers.Add(manager.Pointer))
            {
                TrialRepairLog.Write("[enemy-action-repair] READY manager=" + manager.Pointer +
                    "; doubleDaggerDmgFixed=" + damageRepaired + "/" + doubleDaggerActions.Length +
                    "; doubleDaggerReactions=" + daggerReactionsUpdated +
                    "; staffSpawnsFixed=" + staffSpawnsRepaired +
                    "; staffReactions=" + staffReactionsUpdated);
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
