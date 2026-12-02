using System;
using System.Collections.Generic;
using Il2CppQuantum;

namespace Preflight
{
    internal static class ActionPreflight
    {
        // Callers supply the resolver for their lifecycle phase. Return the first refusal.
        internal static string Inspect(CommonActionData action, Func<long, bool, string> target,
            Func<QuantumWeaponCollider, string> collider = null)
        {
            var seen = new HashSet<IntPtr>();
            string reason = null;
            void Target(AssetGuid id, bool projectile, string field)
            {
                reason ??= Policy.TargetFailure(id.Value, projectile, field, target);
            }
            void Colliders(Il2CppSystem.Collections.Generic.List<QuantumWeaponCollider> list)
            {
                if (collider == null || list == null) return;
                for (int i = 0; i < list.Count && reason == null; i++) reason = collider(list[i]);
            }
            void Timeline(TimelineActionData t)
            {
                if (reason != null || t == null || !seen.Add(t.Pointer)) return;
                var spawns = t.SpawnEntityEvents;
                for (int i = 0; spawns != null && i < spawns.Count && reason == null; i++)
                    Target(spawns[i].entityToSpawn.Id, false, "SpawnEntity");
                var shots = t.ProjectileEvents;
                for (int i = 0; shots != null && i < shots.Count && reason == null; i++)
                    Target(shots[i].OverrideProjectile.Id, true, "OverrideProjectile");
                Colliders(t.WeaponColliders);
            }

            var regular = action.TryCast<ActionData>();
            if (regular != null) Timeline(regular.TimelineData);
            var states = action.States;
            for (int i = 0; states != null && i < states.Count && reason == null; i++) Timeline(states[i]);
            var paired = action.TryCast<PairedActionData>();
            if (paired != null)
            {
                var baked = paired.Baked;
                Timeline(baked.AttackerData?.TimelineData);
                Timeline(baked.AttackerMissedData?.TimelineData);
                Timeline(baked.VictimData?.TimelineData);
                var endings = baked.AttackerAlternateEndingsData;
                if (endings != null) foreach (var ending in endings) Timeline(ending?.TimelineData);
                Colliders(baked.WeaponColliders);
            }
            if (action.TryCast<RangedAttackData>() is {} ranged) Target(ranged.ProjectileData.Id, true, "ProjectileData");
            if (action.TryCast<PhaseTransitioningProjectileAttackData>() is {} phase) Target(phase.ProjectileData.Id, true, "ProjectileData");
            if (action.TryCast<GrenadeThrowActionData>() is {} grenade) Target(grenade.ProjectileData.Id, true, "ProjectileData");
            if (action.TryCast<BowAttackData>() is {} bow) Target(bow.OverrideProjectile.Id, true, "OverrideProjectile");
            if (action.TryCast<BowMultishotAttackData>() is {} multi) Target(multi.OverrideProjectile.Id, true, "OverrideProjectile");
            return reason;
        }

        internal static bool IsTargetType(AssetObject asset, bool projectile) => projectile ?
            asset?.TryCast<ProjectileData>() != null : asset?.TryCast<EntityData>() != null;
    }
}
