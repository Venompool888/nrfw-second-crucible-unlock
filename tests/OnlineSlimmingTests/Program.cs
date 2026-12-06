using System;
using System.Collections.Generic;
using System.Linq;
using Nrfw;

internal static class Program
{
    private static int _tests;
    private static int _failures;

    private static int Main()
    {
        Run("ComputeSignature is deterministic, protocol-prefixed, and rejects empty payload", () =>
        {
            Equal("", OnlineSlimmingPolicy.ComputeSignature("crucible", 1, null));
            Equal("", OnlineSlimmingPolicy.ComputeSignature("crucible", 1, ""));
            string s1 = OnlineSlimmingPolicy.ComputeSignature("crucible", 1, "ver=0.12.2|rt=True");
            string s2 = OnlineSlimmingPolicy.ComputeSignature("CRUCIBLE", 1, "ver=0.12.2|rt=True");
            Equal(s1, s2);
            Assert(s1.StartsWith("v1:", StringComparison.Ordinal) && s1.Length == 19, "unexpected sig format: " + s1);
            string otherMod = OnlineSlimmingPolicy.ComputeSignature("spectre", 1, "ver=0.12.2|rt=True");
            Assert(s1 != otherMod, "different mods with same payload must differ");
            string otherFlag = OnlineSlimmingPolicy.ComputeSignature("crucible", 1, "ver=0.12.2|rt=False");
            Assert(s1 != otherFlag, "different sim flag must change signature");
        });

        Run("FormatManifest sorts, lowercases, skips disabled/invalid entries, and round-trips", () =>
        {
            Equal("", OnlineSlimmingPolicy.FormatManifest(null));
            Equal("", OnlineSlimmingPolicy.FormatManifest(new Dictionary<string, string>
            {
                ["crucible"] = "",
                ["spectre"] = "   ",
                ["bad=id"] = "v1:AAAA",
                ["good"] = "bad;sig"
            }));

            string manifest = OnlineSlimmingPolicy.FormatManifest(new[]
            {
                new KeyValuePair<string, string>("Spectre", "v1:2222"),
                new KeyValuePair<string, string>("crucible", "v1:1111"),
                new KeyValuePair<string, string>("echocombo", ""),
                new KeyValuePair<string, string>("necromancy", "v1:3333"),
            });
            Equal("v1|crucible=v1:1111;necromancy=v1:3333;spectre=v1:2222", manifest);

            var parsed = OnlineSlimmingPolicy.ParseManifest(manifest);
            Equal(3, parsed.Count);
            Equal("v1:1111", parsed["crucible"]);
            Equal("v1:3333", parsed["necromancy"]);
            Equal("v1:2222", parsed["spectre"]);
        });

        Run("ParseManifest fails closed on unsupported/missing prefix and merges legacy arsenal key", () =>
        {
            Equal(0, OnlineSlimmingPolicy.ParseManifest(null).Count);
            Equal(0, OnlineSlimmingPolicy.ParseManifest("").Count);
            Equal(0, OnlineSlimmingPolicy.ParseManifest("crucible=v1:1111").Count);
            Equal(0, OnlineSlimmingPolicy.ParseManifest("v2|crucible=v1:1111").Count);
            Equal(0, OnlineSlimmingPolicy.ParseManifest("v1|brokenpair;=v1:1;empty=").Count);

            var withLegacy = OnlineSlimmingPolicy.ParseManifest("v1|crucible=v1:1111", "v1:AAA");
            Equal("v1:1111", withLegacy["crucible"]);
            Equal("v1:AAA", withLegacy["arsenal"]);

            var explicitBeatsLegacy = OnlineSlimmingPolicy.ParseManifest("v1|arsenal=v1:NEW", "v1:OLD");
            Equal("v1:NEW", explicitBeatsLegacy["arsenal"]);
        });

        Run("EvaluateMod allows offline unconditionally and fails closed when online room is unavailable", () =>
        {
            var offline = OnlineSlimmingPolicy.EvaluateMod("crucible", isOffline: true, slimmingEnabled: true, isOfflineOnly: false,
                roomPresent: false, peers: null, localSignature: "");
            Assert(offline.Allowed && offline.Reason == "Offline", "offline should allow");

            var unknownOutsideRoom = OnlineSlimmingPolicy.EvaluateMod("crucible", isOffline: null, slimmingEnabled: true, isOfflineOnly: false,
                roomPresent: false, peers: null, localSignature: "v1:1111");
            Assert(!unknownOutsideRoom.Allowed && unknownOutsideRoom.Reason == "RoomUnavailable", "unknown offline flag outside room must fail closed");

            var onlineNoRoom = OnlineSlimmingPolicy.EvaluateMod("crucible", isOffline: false, slimmingEnabled: true, isOfflineOnly: false,
                roomPresent: false, peers: null, localSignature: "v1:1111");
            Assert(!onlineNoRoom.Allowed && onlineNoRoom.Reason == "RoomUnavailable", "online without room must fail closed");

            var inactiveOnly = OnlineSlimmingPolicy.EvaluateMod("crucible", isOffline: false, slimmingEnabled: true, isOfflineOnly: false,
                roomPresent: true, peers: new[] { new OnlineSlimPeerSnapshot(1, IsLocal: false, IsInactive: true, null) }, localSignature: "v1:1111");
            Assert(!inactiveOnly.Allowed && inactiveOnly.Reason == "NoActivePeers", "no active peers must fail closed");
        });

        Run("EvaluateMod enforces offline-only mods, disabled config, and local disabled", () =>
        {
            var localPeer = new[]
            {
                new OnlineSlimPeerSnapshot(1, IsLocal: true, IsInactive: false, new Dictionary<string, string> { ["echocombo"] = "v1:ECHO" })
            };
            var offlineOnly = OnlineSlimmingPolicy.EvaluateMod("echocombo", isOffline: false, slimmingEnabled: false, isOfflineOnly: true,
                roomPresent: true, peers: localPeer, localSignature: "v1:ECHO");
            Assert(!offlineOnly.Allowed && offlineOnly.Reason == "OfflineOnlyMod", "offline-only mod must stay disabled online");

            var slimOff = OnlineSlimmingPolicy.EvaluateMod("crucible", isOffline: false, slimmingEnabled: false, isOfflineOnly: false,
                roomPresent: true, peers: new[] { new OnlineSlimPeerSnapshot(2, IsLocal: false, IsInactive: false, null) }, localSignature: "v1:1111");
            Assert(slimOff.Allowed && slimOff.Reason == "SlimmingDisabledByConfig", "disabling slimming allows online mod");

            var localDisabled = OnlineSlimmingPolicy.EvaluateMod("spectre", isOffline: false, slimmingEnabled: true, isOfflineOnly: false,
                roomPresent: true, peers: localPeer, localSignature: "");
            Assert(!localDisabled.Allowed && localDisabled.Reason == "LocalModDisabled", "locally disabled mod must stay disabled");
        });

        Run("EvaluateMod decides per-mod independently for partial peer overlap, mismatch, and mid-session join/leave", () =>
        {
            string sigCrucible = "v1:CRUCIBLE";
            string sigNecro = "v1:NECRO";
            string sigSpectre = "v1:SPECTRE";

            // Actor 1 (local) has crucible+necromancy+spectre.
            // Actor 2 has crucible only (missing necromancy, mismatched spectre).
            // Actor 3 is inactive vanilla peer (must be ignored).
            var peers = new[]
            {
                new OnlineSlimPeerSnapshot(1, IsLocal: true, IsInactive: false, null),
                new OnlineSlimPeerSnapshot(2, IsLocal: false, IsInactive: false, new Dictionary<string, string>
                {
                    ["crucible"] = sigCrucible,
                    ["spectre"] = "v1:OLD_SPECTRE"
                }),
                new OnlineSlimPeerSnapshot(3, IsLocal: false, IsInactive: true, null),
            };

            var vCrucible = OnlineSlimmingPolicy.EvaluateMod("crucible", false, true, false, true, peers, sigCrucible);
            Assert(vCrucible.Allowed && vCrucible.Reason == "AllPeersMatched" && vCrucible.ActivePeerCount == 2 && vCrucible.MatchedPeerCount == 2,
                "crucible shared by all active peers must stay allowed");

            var vNecro = OnlineSlimmingPolicy.EvaluateMod("necromancy", false, true, false, true, peers, sigNecro);
            Assert(!vNecro.Allowed && vNecro.Reason == "PeerMissingMod" && vNecro.MissingActors.SequenceEqual(new[] { 2 }) && vNecro.MismatchActors.Length == 0,
                "necromancy missing on actor 2 must be disabled");

            var vSpectre = OnlineSlimmingPolicy.EvaluateMod("spectre", false, true, false, true, peers, sigSpectre);
            Assert(!vSpectre.Allowed && vSpectre.Reason == "PeerSignatureMismatch" && vSpectre.MismatchActors.SequenceEqual(new[] { 2 }) && vSpectre.MissingActors.Length == 0,
                "spectre mismatched on actor 2 must be disabled");

            // Combined missing + mismatch across unsorted actor IDs.
            var mixedPeers = new[]
            {
                new OnlineSlimPeerSnapshot(1, IsLocal: true, IsInactive: false, null),
                new OnlineSlimPeerSnapshot(5, IsLocal: false, IsInactive: false, null),
                new OnlineSlimPeerSnapshot(4, IsLocal: false, IsInactive: false, new Dictionary<string, string> { ["crucible"] = "v1:WRONG" }),
                new OnlineSlimPeerSnapshot(2, IsLocal: false, IsInactive: false, null),
                new OnlineSlimPeerSnapshot(3, IsLocal: false, IsInactive: false, new Dictionary<string, string> { ["crucible"] = sigCrucible }),
            };
            var vMixed = OnlineSlimmingPolicy.EvaluateMod("crucible", false, true, false, true, mixedPeers, sigCrucible);
            Assert(!vMixed.Allowed && vMixed.Reason == "PeersMissingAndMismatch", "mixed reason expected");
            Assert(vMixed.MissingActors.SequenceEqual(new[] { 2, 5 }), "sorted missing actors expected");
            Assert(vMixed.MismatchActors.SequenceEqual(new[] { 4 }), "sorted mismatch actors expected");
            Equal(5, vMixed.ActivePeerCount);
            Equal(2, vMixed.MatchedPeerCount);

            // Mid-session leave of non-matching peer restores allowed state.
            var afterLeave = new[]
            {
                new OnlineSlimPeerSnapshot(1, IsLocal: true, IsInactive: false, null),
                new OnlineSlimPeerSnapshot(3, IsLocal: false, IsInactive: false, new Dictionary<string, string> { ["crucible"] = sigCrucible }),
            };
            var vRestored = OnlineSlimmingPolicy.EvaluateMod("crucible", false, true, false, true, afterLeave, sigCrucible);
            Assert(vRestored.Allowed && vRestored.Reason == "AllPeersMatched" && vRestored.MatchedPeerCount == 2,
                "leaving of mismatched peer must re-enable mod");
        });

        Run("EvaluateForSystemSetup and VersionLabel slimmed badge suffix", () =>
        {
            Assert(OnlineSlimmingPolicy.EvaluateForSystemSetup(inOnlineRoom: false, slimmingEnabled: true, isOfflineOnly: false, currentOnlineAllowed: false),
                "pre-room / offline system setup must allow");
            Assert(!OnlineSlimmingPolicy.EvaluateForSystemSetup(inOnlineRoom: true, slimmingEnabled: false, isOfflineOnly: true, currentOnlineAllowed: true),
                "online offline-only system setup must disallow");
            Assert(OnlineSlimmingPolicy.EvaluateForSystemSetup(inOnlineRoom: true, slimmingEnabled: false, isOfflineOnly: false, currentOnlineAllowed: false),
                "online slimming disabled allows system setup");
            Assert(!OnlineSlimmingPolicy.EvaluateForSystemSetup(inOnlineRoom: true, slimmingEnabled: true, isOfflineOnly: false, currentOnlineAllowed: false),
                "online slimmed mod skips system setup");
            Assert(OnlineSlimmingPolicy.EvaluateForSystemSetup(inOnlineRoom: true, slimmingEnabled: true, isOfflineOnly: false, currentOnlineAllowed: true),
                "online matched mod allows system setup");

            Equal("", OnlineSlimmingPolicy.FormatSlimmedBadgeSuffix(null));
            Equal("", OnlineSlimmingPolicy.FormatSlimmedBadgeSuffix(new[] { "", "  " }));
            Equal(" · 联机瘦身(已禁用: 幽灵术, 死灵法术)",
                OnlineSlimmingPolicy.FormatSlimmedBadgeSuffix(new[] { "死灵法术", "幽灵术", "死灵法术" }));

            string badge = VersionLabel.Format("0.12.2", "abcdef123", false, "public", false, false, new[] { "死灵法术" });
            Equal("NRFW 公开版 0.12.2 · abcdef1 · 联机瘦身(已禁用: 死灵法术)", badge);
            string unsupported = VersionLabel.Format("0.12.2", "abcdef123", false, "public", false, true, new[] { "死灵法术" });
            Equal("NRFW 公开版 0.12.2 · 版本不符，已停用", unsupported);
        });

        Console.WriteLine($"OnlineSlimmingTests: {_tests - _failures}/{_tests} passed.");
        return _failures == 0 ? 0 : 1;
    }

    private static void Run(string name, Action body)
    {
        _tests++;
        try { body(); Console.WriteLine("PASS " + name); }
        catch (Exception ex) { _failures++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
    }

    private static void Assert(bool cond, string message)
    {
        if (!cond) throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected <{expected}>; actual <{actual}>");
    }
}
