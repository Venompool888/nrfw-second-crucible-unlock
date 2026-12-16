using System;
using System.Collections.Generic;
using Il2CppQuantum;

namespace Necromancy;

// Simulation-thread only. Reject the whole rule, not just the failed cycle/entrance step.
internal sealed class ConfiguredActions
{
    private readonly HashSet<(object Rule, long Receiver)> _refused = new();
    internal void Clear() => _refused.Clear();

    internal ActionData[] Resolve(Frame f, object rule, string label, long[] ids, long pose, Action<string> log, out ActionData player, long receiver = 0)
    {
        player = null;
        if (_refused.Contains((rule, receiver))) return null;
        long checking = 0;
        try
        {
            ActionData Read(long guid, long npc)
            {
                checking = guid;
                var action = f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<ActionData>();
                if (action == null) throw new InvalidOperationException("missing ActionData");
                Inspect(f, action, npc);
                return action;
            }
            var result = new ActionData[ids.Length];
            for (int i = 0; i < ids.Length; i++) result[i] = Read(ids[i], receiver);
            if (pose != 0) player = Read(pose, 0);
            return result;
        }
        catch (Exception e)
        {
            _refused.Add((rule, receiver));
            log($"configured action REJECTED rule={label} receiver={receiver} action={checking} {e.Message}");
            return null;
        }
    }

    private static void Inspect(Frame f, ActionData action, long receiver)
    {
        void Target(AssetGuid id, bool shot, string field)
        {
            if (id.Value == 0) return;
            try
            {
                var slot = f.InstanceDataStorage.m_storageEntityData;
                if (!slot.m_lookup.TryGetValue(id.Value, out int index) || index <= 0 || index > slot.m_storage.Count)
                    throw new InvalidOperationException("storage missing");
                var row = slot.m_storage[index - 1];
                var resolved = id.IsDynamic ? f.DynamicAssetDB.FindAsset(id) : f.Context.ResourceManager.GetAsset(id);
                if (row == null || row.Guid.Value != id.Value || resolved?.Pointer != row.Pointer ||
                    (shot ? row.TryCast<ProjectileData>() == null : row.TryCast<EntityData>() == null))
                    throw new InvalidOperationException("asset/storage mismatch");
            }
            catch (Exception e) { throw new InvalidOperationException($"{field} target={id.Value} {e.Message}", e); }
        }
        void Collider(QuantumWeaponCollider c)
        {
            if (c.IsOptional) return;
            var id = c.ColliderIdRef;
            AssetObject Find(AssetGuid guid) => guid.Value == 0 ? null : f.Context.ResourceManager.GetAsset(guid);
            bool Has(AssetGuid set) => Find(set)?.TryCast<WeaponColliderData>()?.GetCollider(id) != null;
            if (Has(new AssetGuid { Value = 3133862219021594104L })) return;
            var npc = Find(new AssetGuid { Value = receiver })?.TryCast<NpcData>();
            var prototype = npc == null ? null : Find(npc.EntityDataAssetRef.Id)?.TryCast<NpcEntityData>();
            if (prototype == null || !Has(prototype.ColliderData.Id))
                throw new InvalidOperationException($"required collider not proven target={id.Id.Value}");
        }
        void Timeline(TimelineActionData t)
        {
            if (t == null) return;
            var spawns = t.SpawnEntityEvents;
            for (int i = 0; spawns != null && i < spawns.Count; ++i) Target(spawns[i].entityToSpawn.Id, false, "SpawnEntity");
            var shots = t.ProjectileEvents;
            for (int i = 0; shots != null && i < shots.Count; ++i) Target(shots[i].OverrideProjectile.Id, true, "OverrideProjectile");
            var colliders = t.WeaponColliders;
            for (int i = 0; colliders != null && i < colliders.Count; ++i) Collider(colliders[i]);
        }
        Timeline(action.TimelineData);
        var states = action.States;
        for (int i = 0; states != null && i < states.Count; i++) Timeline(states[i]);
        if (action.TryCast<PairedActionData>() is {} pair)
        {
            var b = pair.Baked;
            Timeline(b.AttackerData?.TimelineData); Timeline(b.AttackerMissedData?.TimelineData); Timeline(b.VictimData?.TimelineData);
            var colliders = b.WeaponColliders;
            for (int i = 0; colliders != null && i < colliders.Count; ++i) Collider(colliders[i]);
            var endings = b.AttackerAlternateEndingsData;
            if (endings != null) foreach (var end in endings) Timeline(end?.TimelineData);
        }
        if (action.TryCast<RangedAttackData>() is {} r) Target(r.ProjectileData.Id, true, "ProjectileData");
        if (action.TryCast<PhaseTransitioningProjectileAttackData>() is {} p) Target(p.ProjectileData.Id, true, "ProjectileData");
        if (action.TryCast<GrenadeThrowActionData>() is {} g) Target(g.ProjectileData.Id, true, "ProjectileData");
        if (action.TryCast<BowAttackData>() is {} b1) Target(b1.OverrideProjectile.Id, true, "OverrideProjectile");
        if (action.TryCast<BowMultishotAttackData>() is {} b2) Target(b2.OverrideProjectile.Id, true, "OverrideProjectile");
    }
}
