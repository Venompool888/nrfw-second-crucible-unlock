namespace Preflight
{
    internal enum ColliderResult { Accept, Warn, Reject }

    internal static class Policy
    {
        internal static string TargetFailure(long guid, bool projectile, string field, System.Func<long, bool, string> lookup)
        {
            if (guid == 0) return null;
            string miss;
            try { miss = lookup(guid, projectile); }
            catch (System.Exception e) { miss = "preflight read failed: " + e.GetType().Name; }
            return miss == null ? null : $"{field} target={guid} {miss}";
        }

        internal static bool PrefixTarget(bool resolved, bool stripped, bool dynamic) => resolved && !stripped && !dynamic;
        internal static bool RuntimeTarget(bool resolved, bool registered) => resolved && registered;
        internal static ColliderResult Collider(bool found, bool optional) => found ? ColliderResult.Accept :
            optional ? ColliderResult.Warn : ColliderResult.Reject;
    }
}
