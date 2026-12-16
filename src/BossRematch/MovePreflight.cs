using System;
using System.Collections.Generic;
using System.Text.Json;
using Il2CppQuantum;
using Preflight;

namespace BossRematch
{
    internal sealed class MovePreflight
    {
        private readonly Frame _frame;
        private readonly Dictionary<(long, long), bool> _decisions = new();
        internal int Skipped { get; private set; }
        private static readonly Lazy<HashSet<long>> Stripped = new(() =>
        {
            using var stream = typeof(MovePreflight).Assembly.GetManifestResourceStream("stripped_guids.json");
            var set = JsonSerializer.Deserialize<HashSet<long>>(stream);
            return set?.Count == 4475 ? set : throw new InvalidOperationException("invalid stripped set");
        });

        internal MovePreflight(Frame frame) => _frame = frame;
        private AssetObject Static(long id) => _frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = id });

        internal bool Allow(long host, long action, EnemyWeaponData weapon = null)
        {
            if (!_decisions.TryGetValue((host, action), out bool allowed))
            {
                string miss;
                try
                {
                    var data = Static(action)?.TryCast<CommonActionData>();
                    var warned = new HashSet<long>();
                    miss = data == null ? $"target={action} action missing" : ActionPreflight.Inspect(data, Target, c =>
                    {
                        var id = c.ColliderIdRef;
                        switch (Policy.Collider(HasCollider(host, weapon, id), c.IsOptional))
                        {
                            case ColliderResult.Reject: return $"required collider missing target={id.Id.Value}";
                            case ColliderResult.Warn:
                                if (warned.Add(id.Id.Value)) BossRematchLog.Write($"[moves] optional collider missing host={host} action={action} target={id.Id.Value}");
                                break;
                        }
                        return null;
                    });
                }
                catch (Exception ex) { miss = "preflight read failed: " + ex.GetType().Name; }
                allowed = miss == null;
                if (!allowed) BossRematchLog.Write($"[moves] skipped host={host} action={action} {miss}");
                _decisions.Add((host, action), allowed);
            }
            if (!allowed) Skipped++;
            return allowed;
        }

        private string Target(long guid, bool projectile)
        {
            var id = new AssetGuid { Value = guid };
            bool stripped = Stripped.Value.Contains(id.Value);
            bool dynamic = id.IsDynamic;
            bool resolved = !dynamic && !stripped && ActionPreflight.IsTargetType(Static(id.Value), projectile);
            return Policy.PrefixTarget(resolved, stripped, dynamic) ? null :
                stripped ? "stripped" : dynamic ? "dynamic before export" : "static asset missing/wrong type";
        }

        private bool HasCollider(long host, EnemyWeaponData weapon, AssetRefWeaponColliderID id)
        {
            // Overlap selects either direct data OR a live armament (05A3CAAB), then tries fallback.
            // Before BuildArmaments there is neither an equipped EntityRef nor a RuntimeArmament to query.
            bool In(long set) => set != 0 && Static(set)?.TryCast<WeaponColliderData>()?.GetCollider(id) != null;
            const long fallback = 3133862219021594104L;
            if (weapon != null) return In(weapon.WeaponCollider.Id.Value) || In(fallback);
            // Check every shipped entity prototype sharing this AI; never borrow another receiver's collider.
            foreach (long prototype in BossRematchPolicy.ReceiverPrototypes[host])
            {
                var receiver = Static(prototype)?.TryCast<NpcEntityData>();
                if (receiver == null || !(In(receiver.ColliderData.Id.Value) || In(fallback))) return false;
            }
            return true;
        }
    }
}
