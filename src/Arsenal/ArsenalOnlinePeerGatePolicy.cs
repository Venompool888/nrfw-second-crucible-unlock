using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Arsenal
{
    internal readonly record struct OnlinePeerInfo(
        int ActorNumber,
        bool IsLocal,
        bool IsInactive,
        string CapabilityTag);

    internal sealed record OnlinePeerGateVerdict(
        bool Allowed,
        string Reason,
        int ActivePeerCount,
        int MatchedPeerCount,
        int[] MissingActors,
        int[] MismatchActors);

    /// <summary>
    /// Pure-managed policy for the all-peers online mod capability gate (T-163).
    /// Zero Unity/IL2CPP dependencies so offline unit tests and CI verify all decision branches.
    /// </summary>
    internal static class ArsenalOnlinePeerGatePolicy
    {
        internal const string CapabilityPropertyKey = "nrfw_arsenal";
        internal const int ProtocolVersion = 1;

        /// <summary>
        /// Computes an FNV-1a 64-bit capability digest over every simulation-affecting configuration flag.
        /// Presentation-only flags (language, icons, view feedback, whip soft physics/VFX/telemetry) are excluded
        /// so peers with different visual preferences still match and stay in deterministic sync.
        /// </summary>
        internal static string ComputeSimulationSignature(ArsenalConfig config)
        {
            var c = config ?? new ArsenalConfig();
            var sb = new StringBuilder();
            sb.Append("v").Append(ProtocolVersion)
              .Append("|sr=").Append(c.EnableShieldRunes ? '1' : '0')
              .Append("|bb=").Append(c.EnableBucklerBoomerang ? '1' : '0')
              .Append("|br=").Append(c.EnableBucklerRicochet ? '1' : '0')
              .Append("|as=").Append(c.ShieldRunesAnyShield ? '1' : '0')
              .Append("|rb=").Append(c.EnableShieldRuneRebalance ? '1' : '0')
              .Append("|sw=").Append(c.EnableShieldShockwave ? '1' : '0')
              .Append("|pp=").Append(c.EnablePlugAndPlayRunes ? '1' : '0')
              .Append("|wq=").Append(c.EnableWeaponsAndQuivers ? '1' : '0')
              .Append("|ar=").Append(c.EnableArmor ? '1' : '0')
              .Append("|cg=").Append(c.EnableClearGems ? '1' : '0')
              .Append("|bl=").Append(c.EnableBleedSystem ? '1' : '0')
              .Append("|bm=").Append(c.EnableBombs ? '1' : '0')
              .Append("|vs=").Append(c.EnableVendorStocking ? '1' : '0')
              .Append("|pw=").Append(c.EnablePlagueWhip ? '1' : '0')
              .Append("|pt=").Append(c.EnablePlagueWhipTipBonus ? '1' : '0');

            ulong hash = 14695981039346656037UL;
            string s = sb.ToString();
            for (int i = 0; i < s.Length; ++i)
            {
                hash ^= s[i];
                hash *= 1099511628211UL;
            }
            return "v" + ProtocolVersion + ":" + hash.ToString("X16", CultureInfo.InvariantCulture);
        }

        internal static OnlinePeerGateVerdict Evaluate(
            bool isOffline,
            bool gateEnabled,
            bool roomPresent,
            IReadOnlyList<OnlinePeerInfo> peers,
            string localSignature,
            bool allowOnlineCoop = false)
        {
            if (isOffline)
                return new OnlinePeerGateVerdict(true, "Offline", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (!allowOnlineCoop)
                return new OnlinePeerGateVerdict(false, "OnlineDisabledInPublicV1", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (!gateEnabled)
                return new OnlinePeerGateVerdict(false, "OnlinePeerGateRequired", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (!roomPresent || peers == null)
                return new OnlinePeerGateVerdict(false, "RoomUnavailable", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (string.IsNullOrEmpty(localSignature))
                return new OnlinePeerGateVerdict(false, "LocalSignatureMissing", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            int active = 0;
            int matched = 0;
            List<int> missing = null;
            List<int> mismatch = null;

            for (int i = 0; i < peers.Count; ++i)
            {
                var p = peers[i];
                if (p.IsInactive) continue;
                ++active;

                if (p.IsLocal)
                {
                    ++matched;
                    continue;
                }

                if (string.IsNullOrEmpty(p.CapabilityTag))
                {
                    missing ??= new List<int>();
                    missing.Add(p.ActorNumber);
                }
                else if (!string.Equals(p.CapabilityTag, localSignature, StringComparison.Ordinal))
                {
                    mismatch ??= new List<int>();
                    mismatch.Add(p.ActorNumber);
                }
                else
                {
                    ++matched;
                }
            }

            if (active == 0)
                return new OnlinePeerGateVerdict(false, "NoActivePeers", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            int[] missingArr = missing != null ? missing.ToArray() : Array.Empty<int>();
            int[] mismatchArr = mismatch != null ? mismatch.ToArray() : Array.Empty<int>();
            Array.Sort(missingArr);
            Array.Sort(mismatchArr);

            if (missingArr.Length > 0 || mismatchArr.Length > 0)
            {
                string reason = missingArr.Length > 0 && mismatchArr.Length > 0
                    ? "PeersMissingAndMismatch"
                    : missingArr.Length > 0 ? "PeerMissingMod" : "PeerConfigOrVersionMismatch";
                return new OnlinePeerGateVerdict(false, reason, active, matched, missingArr, mismatchArr);
            }

            return new OnlinePeerGateVerdict(true, "AllPeersMatched", active, matched, Array.Empty<int>(), Array.Empty<int>());
        }
    }
}
