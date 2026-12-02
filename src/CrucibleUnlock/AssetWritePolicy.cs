using System;

namespace CrucibleUnlock
{
    // A commit is idempotent even if a setter applied its change and then threw.
    internal static class AssetWritePolicy
    {
        internal static bool Ensure(Func<bool> matches, Action write)
        {
            if (matches()) return true;
            write();
            return matches();
        }
    }
}
