namespace Necromancy
{
    internal enum MinionVisualRetention
    {
        Confirmed,
        Recent,
        NativeEffect,
        Expired,
        OrdinaryEntity
    }

    internal static class MinionVisualLifetimePolicy
    {
        internal static bool SameBinding(ulong trackedEntity, ulong currentEntity,
            int trackedViewId, int currentViewId, int trackedComponentId, int currentComponentId) =>
            trackedEntity == currentEntity && trackedViewId == currentViewId &&
            trackedComponentId == currentComponentId;

        // The confirmed frame overrides a remembered formation-slot call or a stock effect left on a pooled view.
        internal static MinionVisualRetention Retention(bool? verifiedRaised, bool effectOnCurrentView, long ageMilliseconds)
        {
            if (verifiedRaised == false) return MinionVisualRetention.OrdinaryEntity;
            if (verifiedRaised == true) return MinionVisualRetention.Confirmed;
            if (ageMilliseconds <= 5000) return MinionVisualRetention.Recent;
            return effectOnCurrentView ? MinionVisualRetention.NativeEffect : MinionVisualRetention.Expired;
        }

        // Unity Destroy is deferred. A component rebound to another verified minion must never be destroyed
        // by its former owner's cleanup. An unknown rebound owner is held until a confirmed frame resolves it.
        internal static bool MayDestroyOwned(bool stillBoundToTrackedEntity, bool? currentRaised)
        {
            if (currentRaised == true) return false;
            return stillBoundToTrackedEntity || currentRaised == false;
        }
    }
}
