using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Nrfw
{
    internal readonly record struct OnlineSlimPeerSnapshot(
        int ActorNumber,
        bool IsLocal,
        bool IsInactive,
        IReadOnlyDictionary<string, string> ModSignatures);

    internal sealed record OnlineSlimVerdict(
        bool Allowed,
        string Reason,
        int ActivePeerCount,
        int MatchedPeerCount,
        int[] MissingActors,
        int[] MismatchActors);

    internal sealed record OnlineSlimmingHookSpec(
        string AssemblyName,
        string TypeName,
        string MethodName,
        string ReturnType,
        string[] ParamTypes,
        string CallbackMethod,
        bool IsPrefix);

    /// <summary>
    /// Pure-managed policy for per-mod online hot-slimming (T-165).
    /// Zero Unity/IL2CPP/Harmony dependencies so offline unit tests verify every decision branch.
    /// </summary>
    internal static class OnlineSlimmingPolicy
    {
        internal const string CapabilityPropertyKey = "nrfw_mods";
        internal const string LegacyArsenalPropertyKey = "nrfw_arsenal";
        internal const string ManifestProtocolPrefix = "v1|";

        internal const string ModCrucible = "crucible";
        internal const string ModNecromancy = "necromancy";
        internal const string ModSpectre = "spectre";
        internal const string ModEchoCombo = "echocombo";

        internal static readonly OnlineSlimmingHookSpec[] HookSpecs =
        {
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.RealtimeClient", "OpCreateRoom", "System.Boolean",
                new[] { "Il2CppPhoton.Realtime.EnterRoomArgs" }, "BeforeEnterRoom", true),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.RealtimeClient", "OpJoinRoom", "System.Boolean",
                new[] { "Il2CppPhoton.Realtime.EnterRoomArgs" }, "BeforeEnterRoom", true),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.RealtimeClient", "OpJoinOrCreateRoom", "System.Boolean",
                new[] { "Il2CppPhoton.Realtime.EnterRoomArgs" }, "BeforeEnterRoom", true),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.RealtimeClient", "OpJoinRandomRoom", "System.Boolean",
                new[] { "Il2CppPhoton.Realtime.JoinRandomRoomArgs" }, "BeforeEnterRoom", true),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.RealtimeClient", "OpJoinRandomOrCreateRoom", "System.Boolean",
                new[] { "Il2CppPhoton.Realtime.JoinRandomRoomArgs", "Il2CppPhoton.Realtime.EnterRoomArgs" }, "BeforeEnterRoom", true),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.RealtimeClient", "OpRejoinRoom", "System.Boolean",
                new[] { "System.String", "Il2CppSystem.Object" }, "BeforeEnterRoom", true),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.ConnectionCallbacksContainer", "OnConnectedToMaster", "Void",
                Array.Empty<string>(), "AfterConnectedToMaster", false),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.MatchMakingCallbacksContainer", "OnJoinedRoom", "Void",
                Array.Empty<string>(), "AfterJoinedRoom", false),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.MatchMakingCallbacksContainer", "OnLeftRoom", "Void",
                Array.Empty<string>(), "AfterLeftRoom", false),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.InRoomCallbacksContainer", "OnPlayerEnteredRoom", "Void",
                new[] { "Il2CppPhoton.Realtime.Player" }, "AfterPlayerEnteredRoom", false),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.InRoomCallbacksContainer", "OnPlayerLeftRoom", "Void",
                new[] { "Il2CppPhoton.Realtime.Player" }, "AfterPlayerLeftRoom", false),
            new("Il2CppPhoton.Realtime", "Il2CppPhoton.Realtime.InRoomCallbacksContainer", "OnPlayerPropertiesUpdate", "Void",
                new[] { "Il2CppPhoton.Realtime.Player", "Il2CppPhoton.Client.PhotonHashtable" }, "AfterPlayerPropertiesUpdate", false),
            new("Il2Cpp__forsaken", "Il2Cppframeworks.session.SessionHandlerOnline", "OnDisconnected", "Void",
                new[] { "Il2CppPhoton.Realtime.DisconnectCause" }, "AfterSessionDisconnected", false),
            new("Il2Cpp__forsaken", "Il2Cppframeworks.session.SessionHandlerOnline", "OnDestroy", "Void",
                Array.Empty<string>(), "AfterSessionDestroyed", false),
        };

        internal static string ComputeSignature(string modId, int protocolVersion, string canonicalPayload)
        {
            if (string.IsNullOrEmpty(canonicalPayload))
                return string.Empty;

            string text = (modId ?? string.Empty).Trim().ToLowerInvariant() + "|" + canonicalPayload;
            ulong hash = 14695981039346656037UL;
            for (int i = 0; i < text.Length; ++i)
            {
                char c = text[i];
                hash ^= (byte)(c & 0xFF);
                hash = unchecked(hash * 1099511628211UL);
                hash ^= (byte)(c >> 8);
                hash = unchecked(hash * 1099511628211UL);
            }

            return "v" + protocolVersion.ToString(CultureInfo.InvariantCulture) + ":" +
                   hash.ToString("X16", CultureInfo.InvariantCulture);
        }

        internal static string FormatManifest(IEnumerable<KeyValuePair<string, string>> enabledModSignatures)
        {
            if (enabledModSignatures == null)
                return string.Empty;

            var sorted = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in enabledModSignatures)
            {
                string id = (pair.Key ?? string.Empty).Trim().ToLowerInvariant();
                string sig = (pair.Value ?? string.Empty).Trim();
                if (id.Length == 0 || sig.Length == 0)
                    continue;
                if (id.IndexOfAny(new[] { '|', ';', '=' }) >= 0 || sig.IndexOfAny(new[] { '|', ';', '=' }) >= 0)
                    continue;
                sorted[id] = sig;
            }

            if (sorted.Count == 0)
                return string.Empty;

            var sb = new StringBuilder(ManifestProtocolPrefix);
            bool first = true;
            foreach (var pair in sorted)
            {
                if (!first) sb.Append(';');
                first = false;
                sb.Append(pair.Key).Append('=').Append(pair.Value);
            }
            return sb.ToString();
        }

        internal static Dictionary<string, string> ParseManifest(string raw, string legacyArsenalTag = null)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(raw) && raw.StartsWith(ManifestProtocolPrefix, StringComparison.Ordinal))
            {
                string body = raw.Substring(ManifestProtocolPrefix.Length);
                string[] entries = body.Split(';', StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < entries.Length; ++i)
                {
                    string entry = entries[i];
                    int eq = entry.IndexOf('=');
                    if (eq <= 0 || eq >= entry.Length - 1)
                        continue;
                    string id = entry.Substring(0, eq).Trim().ToLowerInvariant();
                    string sig = entry.Substring(eq + 1).Trim();
                    if (id.Length > 0 && sig.Length > 0)
                        result[id] = sig;
                }
            }

            if (!string.IsNullOrWhiteSpace(legacyArsenalTag) && !result.ContainsKey("arsenal"))
                result["arsenal"] = legacyArsenalTag.Trim();

            return result;
        }

        internal static OnlineSlimVerdict EvaluateMod(
            string modId,
            bool? isOffline,
            bool slimmingEnabled,
            bool isOfflineOnly,
            bool roomPresent,
            IReadOnlyList<OnlineSlimPeerSnapshot> peers,
            string localSignature)
        {
            if (isOffline == true)
                return new OnlineSlimVerdict(true, "Offline", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (isOfflineOnly)
                return new OnlineSlimVerdict(false, "OfflineOnlyMod", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (!slimmingEnabled)
                return new OnlineSlimVerdict(true, "SlimmingDisabledByConfig", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (string.IsNullOrEmpty(localSignature))
                return new OnlineSlimVerdict(false, "LocalModDisabled", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            if (!roomPresent || peers == null)
                return new OnlineSlimVerdict(false, "RoomUnavailable", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            string normalizedId = (modId ?? string.Empty).Trim().ToLowerInvariant();
            if (normalizedId.Length == 0)
                return new OnlineSlimVerdict(false, "InvalidModId", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            int active = 0;
            int matched = 0;
            List<int> missing = null;
            List<int> mismatch = null;

            for (int i = 0; i < peers.Count; ++i)
            {
                var p = peers[i];
                if (p.IsInactive)
                    continue;
                ++active;

                if (p.IsLocal)
                {
                    ++matched;
                    continue;
                }

                string remoteSig = null;
                if (p.ModSignatures != null)
                    p.ModSignatures.TryGetValue(normalizedId, out remoteSig);

                if (string.IsNullOrEmpty(remoteSig))
                {
                    missing ??= new List<int>();
                    missing.Add(p.ActorNumber);
                }
                else if (!string.Equals(remoteSig, localSignature, StringComparison.Ordinal))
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
                return new OnlineSlimVerdict(false, "NoActivePeers", 0, 0, Array.Empty<int>(), Array.Empty<int>());

            int[] missingArr = missing != null ? missing.ToArray() : Array.Empty<int>();
            int[] mismatchArr = mismatch != null ? mismatch.ToArray() : Array.Empty<int>();
            Array.Sort(missingArr);
            Array.Sort(mismatchArr);

            if (missingArr.Length > 0 || mismatchArr.Length > 0)
            {
                string reason = missingArr.Length > 0 && mismatchArr.Length > 0
                    ? "PeersMissingAndMismatch"
                    : missingArr.Length > 0 ? "PeerMissingMod" : "PeerSignatureMismatch";
                return new OnlineSlimVerdict(false, reason, active, matched, missingArr, mismatchArr);
            }

            return new OnlineSlimVerdict(true, "AllPeersMatched", active, matched, Array.Empty<int>(), Array.Empty<int>());
        }

        internal static bool EvaluateForSystemSetup(
            bool inOnlineRoom,
            bool slimmingEnabled,
            bool isOfflineOnly,
            bool currentOnlineAllowed)
        {
            if (!inOnlineRoom)
                return true;
            if (isOfflineOnly)
                return false;
            if (!slimmingEnabled)
                return true;
            return currentOnlineAllowed;
        }

        internal static string FormatSlimmedBadgeSuffix(IReadOnlyList<string> slimmedDisplayNames)
        {
            if (slimmedDisplayNames == null || slimmedDisplayNames.Count == 0)
                return string.Empty;

            var names = slimmedDisplayNames
                .Where(static n => !string.IsNullOrWhiteSpace(n))
                .Select(static n => n.Trim())
                .Distinct(StringComparer.Ordinal)
                .OrderBy(static n => n, StringComparer.Ordinal)
                .ToArray();

            if (names.Length == 0)
                return string.Empty;

            return " · 联机瘦身(已禁用: " + string.Join(", ", names) + ")";
        }
    }
}
