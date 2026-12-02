using System;
using System.Collections.Generic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using Preflight;

namespace SandboxTools
{
    internal static class NpcPreflight
    {
        internal static string Inspect(Frame frame, long npcGuid)
        {
            long actionId = 0;
            string Refuse(string detail) => $"npc={npcGuid} action={actionId} {detail}";
            AssetObject Resolve(AssetGuid id) => frame.DynamicAssetDB?.FindAsset(id) ?? frame.Context.ResourceManager.GetAsset(id);
            var visited = new HashSet<long>();
            string Target(long guid, bool projectile)
            {
                var id = new AssetGuid { Value = guid };
                var slot = frame.InstanceDataStorage?.m_storageEntityData;
                int index = 0;
                bool registered = slot?.m_lookup?.TryGetValue(id.Value, out index) == true && index > 0;
                AssetObject data = id.IsDynamic ? (registered ? slot.m_storage[index - 1] : null) : frame.Context.ResourceManager.GetAsset(id);
                bool resolved = ActionPreflight.IsTargetType(data, projectile);
                return Policy.RuntimeTarget(resolved, registered) ? null : !registered ? "storage missing" : "asset missing/wrong type";
            }
            string Action(AssetGuid id)
            {
                if (id.Value == 0 || !visited.Add(id.Value)) return null;
                actionId = id.Value;
                var action = Resolve(id)?.TryCast<CommonActionData>();
                return action == null ? $"target={id.Value} action missing" : ActionPreflight.Inspect(action, Target);
            }
            string Selection(ActionSelection entry)
            {
                var reason = Action(entry.Data.Id);
                var combos = entry.ComboParams;
                for (int i = 0; combos != null && i < combos.Length && reason == null; i++) reason = Action(combos[i].Action.Id);
                return reason;
            }
            string List(ActionListContainer list, UnlockActionListContainer unlock)
            {
                var groups = list?.ActionGroups;
                if (groups != null) foreach (var group in groups)
                {
                    var entries = group.Actions;
                    if (entries != null) foreach (var entry in entries)
                        if (Selection(entry) is string miss) return miss;
                }
                var unlocks = unlock?.Actions;
                if (unlocks != null) foreach (var u in unlocks)
                    if (Selection(u.Action) is string miss) return miss;
                return null;
            }
            string Weapon(AssetGuid id)
            {
                if (id.Value == 0) return null;
                actionId = 0;
                var w = Resolve(id)?.TryCast<EnemyWeaponData>();
                return w == null ? $"target={id.Value} weapon missing" : List(w.ActionList, w.UnlockActions);
            }
            try
            {
                var npc = Resolve(new AssetGuid { Value = npcGuid })?.TryCast<NpcData>();
                if (npc == null) return Refuse($"target={npcGuid} npc missing");
                var prototype = npc.EntityDataAssetRef.Id;
                var prototypeMiss = Target(prototype.Value, false);
                if (prototypeMiss != null) return Refuse($"target={prototype.Value} npc prototype {prototypeMiss}");
                var id = npc.ControllerDataAssetRef.Id;
                if (id.Value == 0) return null;
                var ai = Resolve(id)?.TryCast<AiControllerData>();
                if (ai == null) return Refuse($"target={id.Value} controller missing");
                var miss = List(ai.ActionList, ai.UnlockActions);
                var humanoid = ai.TryCast<HumanoidEnemyAiControllerData>();
                if (miss == null && humanoid != null) miss = Weapon(humanoid.Weapon.Id) ?? Weapon(humanoid.OffHandItem.Id);
                return miss == null ? null : Refuse(miss);
            }
            catch (Exception ex) { return Refuse("preflight read failed: " + ex.GetType().Name); }
        }
    }
}
