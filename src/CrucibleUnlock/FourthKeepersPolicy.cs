using System;

namespace CrucibleUnlock
{
    public enum FourthKeeperSlot { None = 0, SwordShield1 = 1, SwordShield2 = 2, GreatSword = 3 }
    public enum FourthKeeperSpawnDecision { Pass = 0, Block = 1, Replace = 2 }
    public enum FourthKeepersGuardAction { RunNative = 0, EnterPhaseOne = 1, DestroyCoordinator = 2, WakePairAndRunNative = 3 }

    // T-089: floor 1 of the fourth trial is the cut "Keepers" encounter (BossBattleType 110,
    // AiCoordinatorSystem.UpdateKeepers). Pure data and decisions only; no game types.
    //
    // Native flow (public beta 22928553, read from UpdateKeepers): the coordinator keeps
    // Agents = [sword-shield 1, sword-shield 2, greatsword]. Phase 1: sword-shield 1 fights
    // alone, the other two are switched off. When it dies, phase 2: the remaining pair wakes
    // up and performs the coordinated blink, dual dash and grab.
    public static class FourthKeepersPolicy
    {
        // Arena hosting the fight: infiniteDungeonArenaW. Not used by the third trial, flat floor.
        public const long ArenaFloorGuid = 3449843559221664373L;
        public const long ArenaChunkGuid = 3955892002784340021L;
        public const long ArenaNuggetGuid = 4131913166896686007L;
        public const long ArenaLightsNuggetGuid = 4277053543262497885L;
        public const long ArenaEnvironmentNuggetGuid = 507936970959980865L;
        public const int ArenaFloorType = 2; // Arena

        // Playlist path of the two-combat-floor route. The classic one-floor route keeps
        // FourthTrialPolicy.Path, so its content and digest do not change.
        public const string Path = "fourth-trial/keepers-broken-vow/playlist";

        public const long CoordinatorGuid = -611686018427287900L;
        public const string CoordinatorPath = "fourth-trial/keepers/coordinator";
        public const int BossBattleTypeKeepers = 110;
        // Native UpdateBossBattle runs GetLiveAgentsInfo / UpdateCulling / UpdateTargeting /
        // UpdateInactivity only for coordinators with ZoneGuid 0. UpdateInactivity heals every live
        // agent (~10 % of current health per second) while any agent's combat timestamp is stale,
        // which made the woken pair unkillable in the 2026-12-02 playtest. A non-zero zone avoided it
        // but also starved <UpdateKeepers>g__SelectRandomTarget, which only picks players whose zone
        // equals the coordinator's: no coordinated blink, dash or grab relay ever ran (2026-12-03
        // playtest). So the zone stays 0 (players in the arena carry zone 0, as in the first playtest)
        // and FourthKeepersRuntime keeps the keepers' combat timestamps current, so UpdateInactivity never heals.
        public const int CoordinatorZoneGuid = 0;
        public const int HumanoidEnemyCharacterType = 21;

        // Instance ids written into the coordinator asset. The mod enters phase 1 itself, so
        // native SortAgentArray never has to match them; they only keep the asset well formed.
        public const long SwordShield1PureId = -900050001L;
        public const long SwordShield2PureId = -900050002L;
        public const long GreatSwordPureId = -900050003L;

        // Static action assets shipped with the game (unreferenced cut content).
        public const long KeepersBlinkGuid = 3343704259559081122L;      // keeperBlinkDodgeLeftData
        public const long GreatSwordDashGuid = 2661299930784519690L;    // enemyKeeperGreatSwordDualDashData
        public const long SwordShieldDashGuid = 2239564534238500356L;   // enemySwordKeeperDualDashData
        public const long SwordShieldGrabGuid = 2830999542154224409L;   // keeperSwordShieldGrabPairedActionData

        public const long GreatSwordGrabGuid = 1484833376915808628L;
        internal const int BlinkDuration = 53885, TeleportStart = 26214, TeleportEnd = 29491, SectionStart = 27525;
        internal const int SectionId = 5, SectionMask = -1, SearchSource = 0, SearchMode = 1;
        internal const bool SearchOrient = true;
        internal const long SearchMin = 294912, SearchMax = 6 * SimulationSecondRaw, SearchY = SimulationSecondRaw,
            SearchAngle = 360 * SimulationSecondRaw;

        internal enum BlinkTimelineShape { Unknown, Original, Patched }

        internal static BlinkTimelineShape BlinkShape(long duration, int[] ids, int regions, bool regionMatches, bool sectionMatches)
        {
            if (duration == BlinkDuration && Array.IndexOf(ids, 2) >= 0 && Array.IndexOf(ids, 7) >= 0)
            {
                if (ids.Length == 2 && regions == 0) return BlinkTimelineShape.Original;
                if (ids.Length == 3 && Array.IndexOf(ids, SectionId) >= 0 && regions == 1 && regionMatches && sectionMatches)
                    return BlinkTimelineShape.Patched;
            }
            return BlinkTimelineShape.Unknown;
        }

        // Greatsword grab gate: the grab asset's own AiAttackResolveParams (0.5..3 m, 100 degree span)
        // rather than the looser 4.5 m / 120 degree selection entry, so the plugin does not start whiffs.
        internal const long GrabMinDistRaw = 32768, GrabMaxDistRaw = 196608, GrabMinCosRaw = 42126; // 0.5 m, 3 m, cos 50 deg
        internal const long GrabEntryDelayRaw = 3 * SimulationSecondRaw, GrabCooldownRaw = 9 * SimulationSecondRaw,
            GrabRejectRetryRaw = 2 * SimulationSecondRaw;
        // Release window handed to the native relay (ctor default 3..4 s). The greatsword grab keeps the
        // victim locked until about 3.23 s and the patched blink reaches section 5 0.42 s after it starts,
        // so the sword-shield must start its blink by about 2.8 s to arrive while the victim is still held.
        internal const long ReleaseWindowMinRaw = 157286, ReleaseWindowMaxRaw = 183501; // 2.4 s, 2.8 s
        // The native relay only blinks the sword-shield to "greatsword + 5 m forward" when that point lies
        // within ArenaRadius of ArenaCenter. The ctor default 15 m is smaller than this arena: in the
        // 2026-12-03 playtest the keepers stood 16.8 m from the centre on median, 21.3 m at p95 and 23 m
        // at most, so all four greatsword grabs were refused a relay. The next playtest (combo-7, 22 m)
        // saw them up to 28.1 m out (the dual dash carries them outward) and refused the relay again.
        // 30 m covers every position observed on this floor and still refuses a point far past it.
        internal const long ArenaRadiusRaw = 30 * SimulationSecondRaw;

        internal static bool GrabClocksReady(long now, long entry, long last) =>
            now - entry >= GrabEntryDelayRaw && (last < 0 || now - last >= GrabCooldownRaw);

        // Distance squared uses raw X/Z differences (32 fractional bits); cosine, height and clocks are 16.16.
        internal static bool CanStartGrab(long distanceSquared, long dy, long cosine, long now, long entry, long last) =>
            distanceSquared >= GrabMinDistRaw * GrabMinDistRaw && distanceSquared <= GrabMaxDistRaw * GrabMaxDistRaw &&
            dy >= -SimulationSecondRaw && dy <= SimulationSecondRaw &&
            cosine >= GrabMinCosRaw && GrabClocksReady(now, entry, last);

        // Arena centre in raw FP (16.16). X/Z: centre of the arena's spawn points; Y: the floor
        // height most of them share. Native blink destinations take their height from Y.
        public const long ArenaCenterXRaw = -118980608L; // -1815.5
        public const long ArenaCenterYRaw = 3606446L;    //    55.03
        public const long ArenaCenterZRaw = -137854976L; // -2103.5

        public const string GreatSwordProfileKey = "keeper_greatsword";
        public const string SwordShieldProfileKey = "keeper_sword_shield_left";

        // Native spawn points of the arena's combat nugget. The three slots have no player-count
        // condition and a zero miss chance, so they also fire for a solo player.
        public const long SwordShield1SpawnerGuid = 1822475288L;
        public const long SwordShield2SpawnerGuid = 814755727L;
        public const long GreatSwordSpawnerGuid = -720022302L;

        private static readonly long[] ArenaSpawners =
        {
            -1572110364L, -1508803857L, -720022302L, -548390834L, -504774955L, -504301384L,
            240659693L, 814755727L, 1083892048L, 1822475288L, 1933077274L
        };

        public static long[] ArenaSpawnerGuids => (long[])ArenaSpawners.Clone();

        public static long[] EntryNuggetGuids => new[] { ArenaNuggetGuid, ArenaLightsNuggetGuid, ArenaEnvironmentNuggetGuid };

        public static long[] RequiredActionGuids =>
            new[] { KeepersBlinkGuid, GreatSwordDashGuid, SwordShieldDashGuid, SwordShieldGrabGuid, GreatSwordGrabGuid };

        public static bool IsPrivateGuid(long guid) => ((ulong)guid >> 62) == 3UL;

        public static bool IsArenaSpawner(long spawnerGuid) => Array.IndexOf(ArenaSpawners, spawnerGuid) >= 0;

        public static FourthKeeperSlot SlotFor(long spawnerGuid)
        {
            if (spawnerGuid == SwordShield1SpawnerGuid) return FourthKeeperSlot.SwordShield1;
            if (spawnerGuid == SwordShield2SpawnerGuid) return FourthKeeperSlot.SwordShield2;
            if (spawnerGuid == GreatSwordSpawnerGuid) return FourthKeeperSlot.GreatSword;
            return FourthKeeperSlot.None;
        }

        public static string ProfileKeyFor(FourthKeeperSlot slot)
        {
            switch (slot)
            {
                case FourthKeeperSlot.SwordShield1:
                case FourthKeeperSlot.SwordShield2: return SwordShieldProfileKey;
                case FourthKeeperSlot.GreatSword: return GreatSwordProfileKey;
                default: return null;
            }
        }

        // Agents[] index the native coordinator expects for a slot.
        public static int AgentIndexFor(FourthKeeperSlot slot)
        {
            switch (slot)
            {
                case FourthKeeperSlot.SwordShield1: return 0;
                case FourthKeeperSlot.SwordShield2: return 1;
                case FourthKeeperSlot.GreatSword: return 2;
                default: return -1;
            }
        }

        // Route for one game, decided in InitializeContentSystem.OnInit. The Keepers floor has
        // never run online, so an online game (or one whose flag cannot be read) keeps the
        // one-floor route with unchanged content.
        public static bool UseKeepersRoute(bool installed, bool? offline, bool restoredEnemiesReady) =>
            installed && offline == true && restoredEnemiesReady;

        // One native spawn-point call. Scope is the private fourth playlist with the Keepers
        // route. Slots become keepers; every other spawn point of that arena stays empty.
        // A slot whose keeper cannot be resolved lets the native enemy through: an arena with
        // no enemy at all would never clear.
        public static FourthKeeperSpawnDecision DecideSpawn(bool keepersRoute, long sourcePlaylist, long spawnerGuid,
            bool replacementReady)
        {
            if (!keepersRoute || sourcePlaylist != FourthTrialPolicy.PrivatePlaylistGuid || !IsArenaSpawner(spawnerGuid))
                return FourthKeeperSpawnDecision.Pass;
            if (SlotFor(spawnerGuid) == FourthKeeperSlot.None) return FourthKeeperSpawnDecision.Block;
            return replacementReady ? FourthKeeperSpawnDecision.Replace : FourthKeeperSpawnDecision.Pass;
        }

        // What to do before one native UpdateKeepers call on the mod's coordinator.
        // "Alive" here means: the entity exists, has an AI controller and has health left.
        // Native code dereferences agents without a null check when it switches the waiting
        // pair off (phase 0) or on (phase 1), its per-tick agent pass dereferences the controller
        // of every agent that still has health, and it never destroys the coordinator; the
        // floor's clear condition waits until that entity is gone. So:
        //   an agent has health but no controller -> destroy
        //   nobody alive                          -> destroy (fight over, or the floor was torn down)
        //   phase 0, all three alive              -> the mod enters phase 1 itself (agents are
        //                                            created in native order, no PureId sort needed)
        //   phase 0, otherwise                    -> destroy
        //   phase 1, the first keeper alive       -> native (it only waits)
        //   phase 1, first dead, pair alive       -> restore the waiting pair's DamageReceiver colliders via
        //                                            BossBattleDirector.SetAvailableForFightStateOnEnemy(..., true),
        //                                            then native (it wakes the pair, phase 2)
        //   phase 1, first dead, pair incomplete  -> destroy; native would "wake" a corpse
        //   phase 2, pair alive                   -> native
        //   phase 2, pair incomplete              -> destroy (nothing left to coordinate)
        public static FourthKeepersGuardAction DecideGuard(int phase, bool firstAlive, bool secondAlive, bool thirdAlive,
            bool healthWithoutController)
        {
            if (healthWithoutController) return FourthKeepersGuardAction.DestroyCoordinator;
            if (!firstAlive && !secondAlive && !thirdAlive) return FourthKeepersGuardAction.DestroyCoordinator;
            bool pairAlive = secondAlive && thirdAlive;
            switch (phase)
            {
                case 0:
                    return firstAlive && pairAlive
                        ? FourthKeepersGuardAction.EnterPhaseOne
                        : FourthKeepersGuardAction.DestroyCoordinator;
                case 1:
                    if (firstAlive) return FourthKeepersGuardAction.RunNative;
                    return pairAlive
                        ? FourthKeepersGuardAction.WakePairAndRunNative
                        : FourthKeepersGuardAction.DestroyCoordinator;
                case 2:
                    return pairAlive
                        ? FourthKeepersGuardAction.RunNative
                        : FourthKeepersGuardAction.DestroyCoordinator;
                default:
                    return FourthKeepersGuardAction.DestroyCoordinator; // unknown phase
            }
        }

        internal const long SimulationSecondRaw = 1L << 16;

        public static bool IsDiagnosticDue(long nowRaw, long lastRaw) => nowRaw - lastRaw >= SimulationSecondRaw;

        public static bool EnteredPhaseTwo(int previousPhase, int phase) => previousPhase == 1 && phase == 2;

        // The waiting pair is switched off from the moment the mod enters phase 1 until native
        // code wakes it for phase 2. A coordinator destroyed in that window (or while entering
        // it) must wake the pair first, or it would stand in the arena with its AI off.
        public static bool ShouldWakePairOnDestroy(int phase) => phase == 0 || phase == 1;
    }
}
