using System;

namespace CrucibleUnlock
{
    public enum FourthKeeperSlot { None = 0, SwordShield1 = 1, SwordShield2 = 2, GreatSword = 3 }
    public enum FourthKeeperSpawnDecision { Pass = 0, Replace = 1 }
    public enum FourthKeepersGuardAction { RunNative = 0, EnterPhaseOne = 1, DestroyCoordinator = 2 }

    // T-089: floor 1 of the fourth trial is the cut "Keepers" encounter (BossBattleType 110,
    // AiCoordinatorSystem.UpdateKeepers), hosted inside the Crucible boss room (infiniteDungeonBossC)
    // using the darakBossFight encounter nugget. Pure data and decisions only; no game types.
    //
    // Native flow (public beta 22928553, read from UpdateKeepers): the coordinator keeps
    // Agents = [sword-shield 1, sword-shield 2, greatsword]. Phase 1: sword-shield 1 fights
    // alone, the other two are switched off. When it dies, phase 2: the remaining pair wakes
    // up and performs the coordinated blink, dual dash and grab.
    public static class FourthKeepersPolicy
    {
        // Floor 1 hosts Keepers in the real Crucible boss room (infiniteDungeonBossC, 402881206395237272)
        // via darakBossFight (1895530167724632230). Floor 2 reuses infiniteDungeonBossC for Broken Vow.
        public const long BossFloorGuid = FourthTrialPolicy.BossFloorGuid;
        public const long BossChunkGuid = 2924819513664309194L;
        public const long BossRoomNuggetGuid = 1895530167724632230L; // darakBossFight
        public const int BossRoomFloorType = 4;
        public const int BossRoomZoneGuid = -874381071; // darakBossBattleDirectorStrategy.ZoneGuid
        public const long BossRoomSpawnerNpcGuid = 92273670L; // npcDarakOutskirts NpcInstanceData.Guid
        public const int BossBattleStatePending = 2; // BossBattleState.Pending

        // Playlist path of the two-combat-floor route. The classic one-floor route keeps
        // FourthTrialPolicy.Path, so its content and digest do not change.
        public const string Path = "fourth-trial/keepers-broken-vow/playlist";

        public const long CoordinatorGuid = -611686018427287900L;
        public const string CoordinatorPath = "fourth-trial/keepers/coordinator";
        public const int BossBattleTypeKeepers = 110;
        // Native UpdateBossBattle runs GetLiveAgentsInfo / UpdateCulling / UpdateTargeting /
        // UpdateInactivity after the per-type handler only for coordinators with ZoneGuid 0 (it re-reads
        // the field after UpdateKeepers returns). Meanwhile <UpdateKeepers>g__SelectRandomTarget only picks
        // players whose active zone equals coordinator->ZoneGuid. Inside darakBossFight's BossBattleZone,
        // the player carries BossRoomZoneGuid (-874381071), which is non-zero: using BossRoomZoneGuid
        // for both CoordinatorZoneGuid and TargetingZoneGuid lets native target selection match the player
        // while keeping UpdateBossBattle's zone-0 culling/inactivity pass permanently disabled.
        public const int CoordinatorZoneGuid = BossRoomZoneGuid;
        public const int TargetingZoneGuid = BossRoomZoneGuid;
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
        internal const long SwordShieldWeaponGuid = 717510086814971040L;

        public const long GreatSwordGrabGuid = 1484833376915808628L;
        internal const long GreatSwordContactRaw = 72089, SwordShieldContactRaw = 56797;
        internal const long HeldDurationRaw = 139810;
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

        // The disabled Stab and Throw selection allows 4.50 m and a 120° cone.
        // The actor lunges 2.52 m. Re-evaluate ShouldLockVictim
        // during the 1.100 s windup so stepping back, flanking, or dodge-rolling causes a clean whiff.
        internal const long GrabMinDistRaw = 32768, GrabMaxDistRaw = 294912, GrabMinCosRaw = 32768; // 0.50 .. 4.50 m, cos 60 deg
        internal const long GrabLockMinDistRaw = 16384, GrabLockMaxDistRaw = 140902, GrabLockMinCosRaw = 53684; // 0.25 m, 2.15 m, cos 35 deg
        internal const long GrabMinDyRaw = -SimulationSecondRaw, GrabMaxDyRaw = 98304; // -1.0 m .. +1.5 m
        internal const long GrabEntryDelayRaw = 2 * SimulationSecondRaw, GrabCooldownRaw = 12 * SimulationSecondRaw,
            GrabRejectRetryRaw = 3 * SimulationSecondRaw, GrabRecoveryRaw = SimulationSecondRaw;

        // Native paired coordination ends immediately on the first loss in phase 2.
        // Only the surviving greatsword may continue its own move, never a relay.
        internal static bool ContinueSoloGrab(int phase, bool firstAlive, bool secondAlive, bool thirdAlive, bool broken) =>
            phase == 2 && !firstAlive && !secondAlive && thirdAlive && !broken;

        internal static bool IsJointMove(long action) =>
            action == KeepersBlinkGuid || action == GreatSwordDashGuid || action == SwordShieldDashGuid;

        internal static long NextGrabWindow(long now, bool refused) =>
            now + (refused ? GrabRejectRetryRaw : GrabRecoveryRaw);

        // Native relay checks VictimLocked twice. Let the shield finish blinking after
        // the last greatsword strike (2.533 s) but before release (3.233 s). Its
        // own 0.867 s windup then leaves a short dodge window. On level ground the
        // throw travels about 9 m and the shield advances 1.1 m during the catch.
        internal const long ReleaseWindowMinRaw = 141558, ReleaseWindowMaxRaw = 154665; // 2.16 .. 2.36 s
        internal const long RelayOffsetRaw = 737280; // 11.25 m along the throw
        // Circular Crucible boss room (infiniteDungeonBossC, X in [-3632.6,-3598.0], Z in [-1544.4,-1504.6], Y ~ 55.33).
        // 22 m covers the playable circle while rejecting out-of-bounds relay points.
        internal const long ArenaRadiusRaw = 22 * SimulationSecondRaw;

        internal static bool GrabClocksReady(long now, long entry, long last) =>
            entry >= 0 && now - entry >= GrabEntryDelayRaw && (last < 0 || now - last >= GrabCooldownRaw);

        // Distance squared uses raw X/Z differences (32 fractional bits); cosine, height and clocks are 16.16.
        internal static bool CanStartGrab(long distanceSquared, long dy, long cosine, long now, long entry, long last, bool victimInvincible = false) =>
            !victimInvincible &&
            distanceSquared >= GrabMinDistRaw * GrabMinDistRaw && distanceSquared <= GrabMaxDistRaw * GrabMaxDistRaw &&
            dy >= GrabMinDyRaw && dy <= SimulationSecondRaw &&
            cosine >= GrabMinCosRaw && GrabClocksReady(now, entry, last);

        internal static bool CanLockGrabVictim(long distanceSquared, long dy, long cosine, bool victimInvincible) =>
            !victimInvincible &&
            distanceSquared >= GrabLockMinDistRaw * GrabLockMinDistRaw && distanceSquared <= GrabLockMaxDistRaw * GrabLockMaxDistRaw &&
            dy >= GrabMinDyRaw && dy <= GrabMaxDyRaw &&
            cosine >= GrabLockMinCosRaw;

        // Sword-shield catches a moving target. Allow the QDB's full reach,
        // but reject a roll, a target behind the shield or a disconnected throw.
        internal const long RelayReachRaw = 3 * SimulationSecondRaw;
        internal static bool CanCatchRelay(long distanceSquared, long dy, long cosine, bool invincible) =>
            !invincible && distanceSquared >= 0 && distanceSquared <= RelayReachRaw * RelayReachRaw &&
            dy >= -SimulationSecondRaw && dy <= 2 * SimulationSecondRaw && cosine >= GrabLockMinCosRaw;

        // Boss room centre & initial trio formation in raw FP (16.16), facing 2.88 rad toward the fog gate.
        public const long ArenaCenterXRaw = -237010944L; // -3616.5
        public const long ArenaCenterYRaw = 3626107L;    //    55.33
        public const long ArenaCenterZRaw = -99745792L;  // -1522.0
        public const long BossRoomFacingRaw = 188744L;   //   ~2.88 rad (faces fog gate at Z=-1543.0)
        public const long FormationYRaw = ArenaCenterYRaw;
        public const long SwordShield1XRaw = -237010944L; // -3616.5
        public const long SwordShield1ZRaw = -99942400L;  // -1525.0
        public const long SwordShield2XRaw = -237273088L; // -3620.5
        public const long SwordShield2ZRaw = -99483648L;  // -1518.0
        public const long GreatSwordXRaw = -236748800L;   // -3612.5
        public const long GreatSwordZRaw = -99483648L;    // -1518.0

        public const string GreatSwordProfileKey = "keeper_greatsword";
        public const string SwordShieldProfileKey = "keeper_sword_shield_left";

        public static readonly BossRoomEncounterSpec KeepersBossRoomSpec = new BossRoomEncounterSpec
        {
            Id = "fourth-trial-keepers-council",
            SourcePlaylistGuid = FourthTrialPolicy.PrivatePlaylistGuid,
            DonorSpawnerNpcGuid = BossRoomSpawnerNpcGuid,
            DonorZoneGuid = BossRoomZoneGuid,
            WakeMode = BossRoomWakeMode.CoordinatorManaged,
            HudMode = BossRoomHudMode.KeepersDynamicMultiBar,
            Members = new[]
            {
                new BossRoomMemberPlacement
                {
                    ProfileKey = SwordShieldProfileKey,
                    UseCustomPosition = true,
                    XRaw = SwordShield1XRaw,
                    YRaw = FormationYRaw,
                    ZRaw = SwordShield1ZRaw,
                    FacingRaw = BossRoomFacingRaw
                },
                new BossRoomMemberPlacement
                {
                    ProfileKey = SwordShieldProfileKey,
                    UseCustomPosition = true,
                    XRaw = SwordShield2XRaw,
                    YRaw = FormationYRaw,
                    ZRaw = SwordShield2ZRaw,
                    FacingRaw = BossRoomFacingRaw
                },
                new BossRoomMemberPlacement
                {
                    ProfileKey = GreatSwordProfileKey,
                    UseCustomPosition = true,
                    XRaw = GreatSwordXRaw,
                    YRaw = FormationYRaw,
                    ZRaw = GreatSwordZRaw,
                    FacingRaw = BossRoomFacingRaw
                }
            }
        };

        public static long[] EntryNuggetGuids => new[] { BossRoomNuggetGuid };

        public static long[] RequiredActionGuids =>
            new[] { KeepersBlinkGuid, GreatSwordDashGuid, SwordShieldDashGuid, SwordShieldGrabGuid, GreatSwordGrabGuid };

        public static bool IsPrivateGuid(long guid) => ((ulong)guid >> 62) == 3UL;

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

        // Boss-room spawn interception: only replace darakBossFight's NPC spawner (92273670)
        // when running the private fourth-trial Keepers route and restored assets are ready.
        public static FourthKeeperSpawnDecision DecideBossRoomSpawn(bool keepersRoute, long sourcePlaylist,
            long spawnerNpcGuid, bool keepersReady) =>
            BossRoomEncounterPolicy.ShouldReplaceStaticTrySpawn(
                keepersRoute && keepersReady, sourcePlaylist, spawnerNpcGuid, false, KeepersBossRoomSpec)
                ? FourthKeeperSpawnDecision.Replace
                : FourthKeeperSpawnDecision.Pass;

        // Only form the Keepers coordinator once the player crosses the fog gate and enters BossBattleState.Pending.
        public static bool ShouldFormCouncilInBossRoom(bool battleFound, int battleState) =>
            BossRoomEncounterPolicy.ShouldFormCouncilOnPending(battleFound, battleState);

        // Suppress Darak's single-boss bottom HUD bar during the Floor 1 Keepers council fight only.
        public static bool ShouldSuppressBossHud(bool keepersRoute, long sourcePlaylist, int zoneGuid) =>
            BossRoomEncounterPolicy.ShouldSuppressBossHud(keepersRoute, sourcePlaylist, zoneGuid, KeepersBossRoomSpec);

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
        //   phase 1, first dead, pair alive       -> native (it wakes the pair, phase 2)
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
                    return firstAlive || pairAlive
                        ? FourthKeepersGuardAction.RunNative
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

        public static bool ShouldEnablePairFightState(int phaseBefore, int phaseAfter) =>
            EnteredPhaseTwo(phaseBefore, phaseAfter);

        // The waiting pair is switched off from the moment the mod enters phase 1 until native
        // code wakes it for phase 2. A coordinator destroyed in that window (or while entering
        // it) must wake the pair first, or it would stand in the arena with its AI off.
        public static bool ShouldWakePairOnDestroy(int phase) => phase == 0 || phase == 1;
    }
}
