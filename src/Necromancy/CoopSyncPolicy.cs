using System;
using System.Collections.Generic;

namespace Necromancy
{
    internal enum CoopSyncMode { Auto, On, Off }

    // What the plugin does to the simulation beyond the shipped raise-minion code. In safe mode every write must be
    // the same on every peer in the same frame, so a feature is allowed only when it reads nothing but frame data,
    // assets and configuration: not who the local player is, and not state the plugin keeps outside the frame
    // (a late joiner's snapshot does not carry that state).
    internal enum CoopFeature
    {
        Lifetime,             // MinionBirth: plugin-side spawn times
        SpacingRings,         // SpacingBase / SpacingRings: values captured at first sight
        AssistTeleport,       // AssistLast cooldown, MinionLastDamage
        BossFollowTeleport,   // BossFollowAnchors timers
        BossIdleFollow,       // BossIdleAnchors / BossTargetSuppressed timers
        ProfileValues,        // per-minion profile numbers written some frames after the spawn event
        StuckHoldTimers,      // HeldStuck duration cap, MinionLastDamage "recently hit"
        RetiredSourceCache,   // RaisedDamageOwners: owners of minions that no longer exist
        ShelfTopUp,           // local hero entering the world
        CodexPlain,           // local hero's bag
        Grants,               // local character name against the local grant record
        ChestCodex,           // local hero opening the chest, local grant record
        ShopRows,             // not a fork risk: unsold stock is saved with the world, and an online world lives on the game's servers
        LocalHeroGate,        // entrance pose limited to the local hero
        AssetPointerIdentity, // dynamic assets compared by object identity (replaced by a snapshot on a late joiner)
        GroundRiseSim,        // restoring immunity and AI needs the local rise record
        GestureReaction,      // LastReaction cooldown and ReactionCycle
        SummonNpcReplacement, // minion_npc depends on the local resource manager loading the requested asset
    }

    internal static class CoopSyncPolicy
    {
        internal const string DefaultMode = "auto";
        internal const int FingerprintInterval = 300;   // verified frames between two fingerprint lines
        internal const int DesyncPollInterval = 60;
        internal const int FingerprintLogLimit = 4000;

        internal static CoopSyncMode ParseMode(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "on": case "true": case "safe": return CoopSyncMode.On;
                case "off": case "false": return CoopSyncMode.Off;
                default: return CoopSyncMode.Auto;
            }
        }

        internal static string ModeText(CoopSyncMode mode) => mode.ToString().ToLowerInvariant();

        // offline == null: the session flag could not be read. Auto then assumes an online session: reduced features
        // are recoverable, a fork between two peers is not.
        internal static bool Safe(CoopSyncMode mode, bool? offline) =>
            mode == CoopSyncMode.On || (mode == CoopSyncMode.Auto && offline != true);

        // Eleanor's restock rows are written at content init, before the first verified frame. They are left out only
        // when the session is known to be online (or coop_sync = on): an unreadable flag keeps the offline behaviour,
        // and rows added by every peer alike cannot fork the simulation.
        internal static bool ShopRows(CoopSyncMode mode, bool? offline) =>
            mode == CoopSyncMode.Off || (mode == CoopSyncMode.Auto && offline != false);

        // Before the first verified frame of a session has been seen.
        internal static bool SafeWhileUndecided(CoopSyncMode mode) => mode != CoopSyncMode.Off;

        // Ground rise keys off the actual world, including when coop_sync is forced on or off.
        internal static bool Allows(CoopFeature feature, bool safe, bool? offline = null) =>
            feature == CoopFeature.GroundRiseSim ? offline == true : !safe;

        internal static string RiseSettings(bool enabled, bool pauseAi, float duration) =>
            FormattableString.Invariant($"{enabled}|{pauseAi}|{duration:R}");

        // Stateless stuck-teleport hold: always next to the owner; inside the pull-back range only while the minion
        // is not following (it has a target). A following minion that is stuck gets the shipped 3 s teleport.
        internal static bool HoldsStuck(bool following, bool withinRange, bool near) => near || (withinRange && !following);

        internal static bool FingerprintDue(int frameNumber, int interval) => interval > 0 && frameNumber > 0 && frameNumber % interval == 0;

        internal const ulong FingerprintSeed = 14695981039346656037UL;

        // FNV-1a over the eight bytes of each value, low byte first.
        internal static ulong Mix(ulong hash, long value)
        {
            ulong v = unchecked((ulong)value);
            for (int i = 0; i < 8; ++i)
            {
                hash ^= (v >> (i * 8)) & 0xFF;
                hash = unchecked(hash * 1099511628211UL);
            }
            return hash;
        }

        // Configuration digest: FNV-1a over the UTF-16 code units, low byte first.
        internal static ulong Digest(string text)
        {
            ulong hash = FingerprintSeed;
            foreach (char c in text ?? "")
            {
                hash ^= (byte)(c & 0xFF);
                hash = unchecked(hash * 1099511628211UL);
                hash ^= (byte)(c >> 8);
                hash = unchecked(hash * 1099511628211UL);
            }
            return hash;
        }

        // rows: one long[] per minion, first element the entity raw value. Sorted here by that value (then by the
        // remaining values) so the caller's iteration order cannot change the result.
        internal static ulong Fingerprint(List<long[]> rows)
        {
            rows.Sort(CompareRows);
            ulong hash = Mix(FingerprintSeed, rows.Count);
            foreach (var row in rows)
            {
                hash = Mix(hash, row.Length);
                foreach (long value in row) hash = Mix(hash, value);
            }
            return hash;
        }

        private static int CompareRows(long[] a, long[] b)
        {
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; ++i)
            {
                // Entity raw values carry the flag bit 63: compare as unsigned.
                int c = unchecked((ulong)a[i]).CompareTo(unchecked((ulong)b[i]));
                if (c != 0) return c;
            }
            return a.Length.CompareTo(b.Length);
        }
    }
}
