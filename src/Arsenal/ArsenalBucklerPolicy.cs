namespace Arsenal
{
    internal enum BucklerRegistrationAction
    {
        // Static export did not run (template missing from the native EntityData slot): do not register.
        Fail,
        // Clone missing from the EntityData slot: call InstanceDataStorageSystem.Add(EntityData).
        Add,
        // Clone already registered for this storage (re-run of OnInit): only read it back.
        Reuse,
    }

    /// <summary>
    /// Pure-managed decisions for the T-087 Round 3 buckler projectile registration (no interop types,
    /// covered by tests/ArsenalTests). The native facts behind them, public build 22928553:
    /// InitializeContentSystem.ExportRandomAssets exports only static QDB assets into
    /// InstanceDataStorageSystem; Storage.Add inserts with ThrowOnExisting; Resolve(EntityDataId)
    /// throws InstanceDataLookupException on a miss; EntityDataRef indices are 1-based.
    /// </summary>
    internal static class ArsenalBucklerPolicy
    {
        internal static BucklerRegistrationAction DecideRegistration(bool templateExported, bool cloneAlreadyPresent)
        {
            if (!templateExported) return BucklerRegistrationAction.Fail;
            return cloneAlreadyPresent ? BucklerRegistrationAction.Reuse : BucklerRegistrationAction.Add;
        }

        internal static bool IsValidStorageIndex(int oneBasedIndex, int count) =>
            oneBasedIndex >= 1 && oneBasedIndex <= count;

        // GetProjectileData guard: substitute the shipped template only when the clone is not usable.
        internal static bool NeedsFallback(bool storageReady, bool nativeResultPresent) =>
            !storageReady || !nativeResultPresent;

        internal static string ReadinessLabel(bool ready) => ready ? "SIM READY" : "DEGRADED";
    }
}
