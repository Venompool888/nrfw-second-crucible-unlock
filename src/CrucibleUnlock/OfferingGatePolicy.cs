using System.Text;

namespace CrucibleUnlock
{
    // T-042 part B. Pure verdict for MakeCrucibleOfferingActionData.Execute (shared by every statue).
    // Inputs are read from the Frame passed to Execute only. The game's own checks (selected playlist key,
    // players counted in the current run) still run natively after an Allow verdict.
    //
    // Coverage (review note): IsPlayerInActiveRun (05F4DE10) uses the same per-character floor test as the game's
    // GetAmountOfPlayersInCurrentRun (05F504C0), which vanilla Execute already refuses on (05A627A3/05A627AA). So for
    // a live run OtherPlayerInRun mostly repeats vanilla (it only adds heroes the native count's component filter
    // skips). After FinalizeCerimCryptRun -> ClearPlayerData that test returns false even for a hero still standing
    // in a trial room (GetFloorIndexForPosition per-character limit 0, 05F4CC90/05F4CCB6/05F4CF9B); that case, the
    // one the maintainer described, is covered only by the area rule below, and only while the offerer at the statue
    // does not itself count as inside the crucible area. The playtest step for it is in docs/tickets/T-042.md.
    internal static class OfferingGatePolicy
    {
        // InfiniteDungeonState: Locked=0, Generating=1, Open=2, Resetting=3, Finished=4.
        internal const int Generating = 1, Resetting = 3, MaxKnownState = 4;
        internal const int MaxSlots = 16;

        internal enum Verdict { Allow, Generating, Resetting, UnknownState, OtherPlayerInRun, OtherPlayerInArea }

        internal struct PlayerSample
        {
            internal int Slot;
            internal bool HasCharacter;  // TryGetCharacterRef(f, slot) succeeded with a valid reference
            internal bool IsOfferer;     // same character (or same hero entity) as the offering hero
            internal bool HeroExists;    // the character's hero exists and is not pending destruction
            internal bool InActiveRun;   // InfiniteDungeonAPI.IsPlayerInActiveRun
            internal bool AreaKnown;     // IsPlayerInsideCrucibleArea was evaluated without error
            internal bool InCrucibleArea;
        }

        internal static Verdict Decide(int dungeonState, bool offererAreaKnown, bool offererInArea, PlayerSample[] players)
        {
            if (dungeonState == Generating) return Verdict.Generating;
            if (dungeonState == Resetting) return Verdict.Resetting;
            if (dungeonState < 0 || dungeonState > MaxKnownState) return Verdict.UnknownState;
            if (players == null) return Verdict.Allow;
            foreach (var p in players)   // live runs: same test as vanilla's own count (see the coverage note)
                if (p.HasCharacter && !p.IsOfferer && p.InActiveRun) return Verdict.OtherPlayerInRun;
            // Self-calibrating area rule: when the offerer at the statue already counts as inside the crucible
            // area, the area test cannot tell the statue hall from a trial and is ignored.
            if (!offererAreaKnown || offererInArea) return Verdict.Allow;
            foreach (var p in players)
                if (p.HasCharacter && !p.IsOfferer && p.HeroExists && p.AreaKnown && p.InCrucibleArea) return Verdict.OtherPlayerInArea;
            return Verdict.Allow;
        }

        internal static string Reason(Verdict verdict)
        {
            switch (verdict)
            {
                case Verdict.Generating: return "generating";
                case Verdict.Resetting: return "resetting";
                case Verdict.UnknownState: return "unknown-state";
                case Verdict.OtherPlayerInRun: return "other-player-in-run";
                case Verdict.OtherPlayerInArea: return "other-player-in-area";
                default: return "allow";
            }
        }

        // players=[slot:inRun/inArea], '*' marks the offerer, '?' an unknown area, '-' a missing hero.
        internal static string FormatPlayers(PlayerSample[] players)
        {
            var text = new StringBuilder("[");
            bool first = true;
            if (players != null)
                foreach (var p in players)
                {
                    if (!p.HasCharacter) continue;
                    if (!first) text.Append(',');
                    first = false;
                    text.Append(p.Slot).Append(':').Append(p.InActiveRun ? '1' : '0').Append('/')
                        .Append(!p.HeroExists ? '-' : !p.AreaKnown ? '?' : p.InCrucibleArea ? '1' : '0');
                    if (p.IsOfferer) text.Append('*');
                }
            return text.Append(']').ToString();
        }

        internal static string FormatRefusal(Verdict verdict, int state, long key, PlayerSample[] players, bool offererAreaKnown, bool offererInArea) =>
            "[offer-gate] REFUSED reason=" + Reason(verdict) + " state=" + state + " key=" + key +
            " offererArea=" + (!offererAreaKnown ? "?" : offererInArea ? "1" : "0") + " players=" + FormatPlayers(players);
    }
}
