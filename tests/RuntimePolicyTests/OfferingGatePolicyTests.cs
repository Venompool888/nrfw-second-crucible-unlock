using System;
using CrucibleUnlock;
using static CrucibleUnlock.OfferingGatePolicy;

// T-042: offering gate verdict table (frame-only inputs).
internal static class OfferingGatePolicyTests
{
    private static int _checks;
    private static void Check(bool value, string label) { if (!value) throw new Exception("FAIL: " + label); ++_checks; }

    private static PlayerSample Self(int slot = 0, bool area = false, bool areaKnown = true) =>
        new PlayerSample { Slot = slot, HasCharacter = true, IsOfferer = true, HeroExists = true, AreaKnown = areaKnown, InCrucibleArea = area };
    private static PlayerSample Other(int slot, bool run = false, bool area = false, bool hero = true, bool areaKnown = true, bool character = true) =>
        new PlayerSample { Slot = slot, HasCharacter = character, HeroExists = hero, InActiveRun = run, AreaKnown = areaKnown, InCrucibleArea = area };

    public static void Run()
    {
        _checks = 0;
        var solo = new[] { Self() };
        var idle = new[] { Self(), Other(1), new PlayerSample { Slot = 2 }, new PlayerSample { Slot = 3 } };

        // Dungeon state.
        Check(Decide(0, true, false, idle) == Verdict.Allow, "Locked idle co-op hub allows");
        Check(Decide(2, true, false, idle) == Verdict.Allow, "Open idle co-op hub allows");
        Check(Decide(4, true, false, solo) == Verdict.Allow, "Finished is a known state left to vanilla");
        Check(Decide(1, true, false, solo) == Verdict.Generating, "Generating refuses");
        Check(Decide(3, true, false, solo) == Verdict.Resetting, "Resetting refuses");
        Check(Decide(5, true, false, solo) == Verdict.UnknownState && Decide(7, true, false, solo) == Verdict.UnknownState &&
            Decide(-1, true, false, solo) == Verdict.UnknownState, "unknown states refuse");
        Check(Decide(2, false, false, null) == Verdict.Allow, "no player data leaves it to vanilla");

        // Solo play is never blocked by players.
        Check(Decide(2, true, false, solo) == Verdict.Allow && Decide(2, true, true, new[] { Self(area: true) }) == Verdict.Allow &&
            Decide(2, false, false, new[] { Self(areaKnown: false) }) == Verdict.Allow, "solo offerer always allowed in Open");
        var selfInRun = Self(); selfInRun.InActiveRun = true;
        Check(Decide(2, true, false, new[] { selfInRun }) == Verdict.Allow, "offerer's own run flag is excluded");

        // Another player inside a trial.
        Check(Decide(2, true, false, new[] { Self(), Other(1, run: true) }) == Verdict.OtherPlayerInRun, "partner in active run refuses");
        Check(Decide(0, true, true, new[] { Other(0, run: true), Self(1, area: true) }) == Verdict.OtherPlayerInRun,
            "in-run rule applies even when the statue hall counts as inside");
        Check(Decide(2, true, false, new[] { Self(), Other(1, run: true, character: false) }) == Verdict.Allow, "empty slot ignored");
        Check(Decide(2, true, false, new[] { Self(), Other(1), Other(2), Other(3, run: true) }) == Verdict.OtherPlayerInRun, "any of four slots");

        // Self-calibrating area rule.
        Check(Decide(2, true, false, new[] { Self(), Other(1, area: true) }) == Verdict.OtherPlayerInArea, "partner inside area while offerer outside refuses");
        Check(Decide(2, true, true, new[] { Self(area: true), Other(1, area: true) }) == Verdict.Allow, "statue hall counts as inside: area test ignored");
        Check(Decide(2, false, false, new[] { Self(areaKnown: false), Other(1, area: true) }) == Verdict.Allow, "offerer area unknown: area test ignored");
        Check(Decide(2, true, false, new[] { Self(), Other(1, area: true, areaKnown: false) }) == Verdict.Allow, "partner area unknown ignored");
        Check(Decide(2, true, false, new[] { Self(), Other(1, area: true, hero: false) }) == Verdict.Allow, "partner without a live hero ignored for area");
        Check(Decide(2, true, false, new[] { Self(), Other(1, area: true, character: false) }) == Verdict.Allow, "slot without character ignored for area");

        // Precedence.
        Check(Decide(1, true, false, new[] { Self(), Other(1, run: true, area: true) }) == Verdict.Generating, "state before players");
        Check(Decide(2, true, false, new[] { Self(), Other(1, area: true), Other(2, run: true) }) == Verdict.OtherPlayerInRun, "in-run before area");

        // Log text.
        Check(Reason(Verdict.OtherPlayerInRun) == "other-player-in-run" && Reason(Verdict.OtherPlayerInArea) == "other-player-in-area" &&
            Reason(Verdict.Generating) == "generating" && Reason(Verdict.Resetting) == "resetting" && Reason(Verdict.UnknownState) == "unknown-state" &&
            Reason(Verdict.Allow) == "allow", "reason names");
        var mixed = new[] { Self(), Other(1, run: true), Other(2, hero: false), Other(3, areaKnown: false), new PlayerSample { Slot = 4 } };
        Check(FormatPlayers(mixed) == "[0:0/0*,1:1/0,2:0/-,3:0/?]", "players format: " + FormatPlayers(mixed));
        Check(FormatPlayers(null) == "[]" && FormatPlayers(new PlayerSample[0]) == "[]", "empty players format");
        Check(FormatRefusal(Verdict.OtherPlayerInRun, 2, 346285554720904463L, new[] { Self(), Other(1, run: true) }, true, false) ==
            "[offer-gate] REFUSED reason=other-player-in-run state=2 key=346285554720904463 offererArea=0 players=[0:0/0*,1:1/0]", "refusal format");
        Check(FormatRefusal(Verdict.Generating, 1, 0, null, false, false).Contains("offererArea=?"), "unknown offerer area format");
        Console.WriteLine("PASS: " + _checks + " offering gate verdict checks (state values, offerer exclusion, area self-calibration); no game assemblies loaded.");
    }
}
