using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using EntityView = Il2CppMoon.Forsaken.EntityView;

namespace CrucibleUnlock
{
    // Bridges cloned dynamic ActionData GUIDs back to the weapon prefab's original
    // ActionView in owner.m_actionViewMap without mutating native dictionary state.
    internal static class EnemyRestorationActionViewBridge
    {
        private static readonly HashSet<string> LoggedBridges = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> LoggedMisses = new HashSet<string>(StringComparer.Ordinal);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ActionView TryResolve(EntityView owner, ActionData action, EnemyRestorationCatalog catalog)
        {
            if (owner == null || action == null || catalog == null) return null;
            long clonedGuid = action.Guid.Value;
            if (clonedGuid >= 0 || !catalog.TryGetActionRepairSourceGuid(clonedGuid, out long sourceGuid))
                return null;
            if (!EnemyRestorationOwnerScope.TryGetProfile(owner, catalog, out var profile))
                return null;
            if (!ProfileOwnsRepair(profile, clonedGuid, sourceGuid))
                return null;
            var map = owner.m_actionViewMap;
            if (map == null || !map.TryGetValue(new AssetGuid { Value = sourceGuid }, out var view) || view == null)
            {
                try
                {
                    if (LoggedMisses.Add(profile.Key + ":" + clonedGuid))
                        TrialRepairLog.Write("[enemy-animation] ACTION VIEW BRIDGE MISS profile=" + profile.Key +
                            "; cloned=" + clonedGuid + "; source=" + sourceGuid + "; entity=" + owner.EntityRef.Raw +
                            "; map=" + (map == null ? "null" : "count=" + map.Count));
                }
                catch { }
                return null;
            }
            try
            {
                if (LoggedBridges.Add(profile.Key + ":" + clonedGuid))
                    TrialRepairLog.Write("[enemy-animation] ACTION VIEW BRIDGED profile=" + profile.Key +
                        "; cloned=" + clonedGuid + "; source=" + sourceGuid + "; entity=" + owner.EntityRef.Raw);
            }
            catch { }
            return view;
        }

        private static bool ProfileOwnsRepair(EnemyRestorationProfile profile, long clonedGuid, long sourceGuid)
        {
            var repairs = profile?.ActionRepairs;
            if (repairs == null) return false;
            for (int i = 0; i < repairs.Length; ++i)
            {
                var r = repairs[i];
                if (r != null && r.ClonedActionGuid == clonedGuid && r.SourceActionGuid == sourceGuid)
                    return true;
            }
            return false;
        }

        public static void StopWithoutUnityReads()
        {
            LoggedBridges.Clear();
            LoggedMisses.Clear();
        }
    }
}
