using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace NRFW.WingedMother
{
    public enum FeatureProvenance
    {
        Native = 0,
        RestoredNativeAsset = 1,
        NativeBugFix = 2,
        ModCompletion = 3,
        ModSubstitution = 4,
    }

    public readonly struct MoveInfo
    {
        public string Key { get; }
        public string DisplayName { get; }
        public FeatureProvenance Provenance { get; }
        public bool IsSummon { get; }

        public MoveInfo(string key, string displayName, FeatureProvenance provenance, bool isSummon)
        {
            Key = key ?? "";
            DisplayName = displayName ?? "";
            Provenance = provenance;
            IsSummon = isSummon;
        }
    }

    public readonly struct AudioCue
    {
        public int AtMs { get; }
        public uint EventId { get; }
        public string EventName { get; }
        public FeatureProvenance Provenance { get; }

        public float AtSec => AtMs / 1000.0f;

        public AudioCue(int atMs, uint eventId, string eventName, FeatureProvenance provenance)
        {
            AtMs = atMs;
            EventId = eventId;
            EventName = eventName ?? "";
            Provenance = provenance;
        }
    }

    /// <summary>
    /// Pure managed GUID catalog, verified build 22928553 constants, and move provenance table
    /// for NRFWWingedMother (T-175). Zero Unity, IL2CPP, Harmony, or MelonLoader dependencies.
    /// </summary>
    public static class WingedMotherCatalog
    {
        public const string Version = "0.1.0-t175.1";
        public const string PluginName = "NRFW Winged Mother";
        public const string PreferencesCategory = "NRFWWingedMother";

        // Verified public Steam build 22928553 constants (file sizes only; never hash).
        public const string ExpectedBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;
        public const long ExpectedQuantumDatabaseSize = 553621468L;

        // Verified HealthComponent unboxed struct field offsets (build 22928553).
        public const int HealthAmountOffset = 0x10;
        public const int HealthMaxAmountOffset = 0x40;

        // Synthetic Boss HUD Zone ID (negative, unused by any shipped BossBattleDirector).
        public const int WingedMotherZoneId = -175001750;

        // Verified combat, summon, and physics constants.
        public const float DonorKillFallHeight = 6.0f;
        public const float MinCeilingDropHeight = 1.5f;
        public const float DefaultCeilingDropHeight = 4.0f;
        public const float SafeMaxCeilingDropHeight = 5.0f;
        public const float ZeroedKillFallMaxCeilingDropHeight = 8.0f;
        public const double EggLayDetachTimeSec = 4.767;
        public const long EggLaySpawnStartTimeRaw = 109227L; // 1.66667s (exact k[100] abdominal expulsion frame)
        public const double NativeTimeInCombatThresholdSec = 30.0;
        public const int DefaultMaxLiveParasites = 3;
        public const int MinMaxLiveParasites = 0;
        public const int MaxMaxLiveParasites = 12;
        public const int DefaultEggLaySpawnCount = 1;
        public const int DefaultScreamMaxPerCast = 2;
        public const int MinPerCastSpawns = 0;
        public const int MaxPerCastSpawns = 6;
        public const double ScreamApplyEffectEndSec = 2.083;
        public const float DefaultScreamRangeMin = 5.0f;
        public const float DefaultScreamRangeMax = 15.0f;
        public const float DefaultSpawnDistanceMeters = 9.0f;
        public const float DefaultDisengageDistanceMeters = 45.0f;
        public const int DefaultVictoryRewardCopper = 500;

        public const string DefaultHotkeyName = "F7";
        public const int DefaultHotkeyVk = 0x76;
        public const double DefaultHotkeyCooldownSec = 1.0;

        // Phase 8 & Run-4 verified combat balance, scaling, and falling-boulder scatter constants.
        public const double BackLegStompFixedCooldownSec = 5.0;
        public const double ScreamTunedCooldownSec = 18.0;
        public const double SummonSharedMinDelaySec = 10.0;
        public const double PincerGrabTunedCooldownSec = 26.0;
        public const double PincerGrabTunedWeight = 1.30;
        public const double Spin360TunedWeight = 1.15;
        public const long EnemyAffixPoiseDamage3Medium = 810518737393086215L;
        public const float ParasiteCombatSpeed = 2.0f;
        public const double FrenzyBoulderHeightY = 8.39;
        public const double FrenzyBoulderRangeMin = 5.0;
        public const double FrenzyBoulderRangeMax = 15.0;
        public const double FrenzyBoulderMinSpacing = 3.0;
        public const int FrenzyBoulderMaxAttempts = 10;
        public const int MinEncounterLevel = 1;
        public const int MaxEncounterLevel = 30;
        public const long PiRaw = 205887L;
        public const long TwoPiRaw = 411775L;

        public const string BossDisplayNameZh = "飞翼母虫";
        public const string BossDisplayNameEn = "The Winged Mother";

        // ---- Shipped Winged Mother GUIDs ----
        public const long NpcSpiderBatBoss = 1782536985815069009L;
        public const long SpiderBatBossEntityData = 3414098678394047752L;
        public const long SpiderBatBossViewData = 1641226093828208997L;
        public const long SpiderBatBossAiController = 583705605399332542L;
        public const long TeamEnemies = 370725232116713263L;
        public const long FallingProjectileData = 3627216774658112655L;
        public const long FallingProjectileViewData = 2029436074316905679L;
        public const long GroundMovement = 3990993984126543463L;

        // 19 AI actions referenced by spiderBatBossAiControllerData (16 Group 0 + 2 Group 1 + 1 OverwhelmedConfig).
        public const long ClawSwipeRightAction = 745587899467888719L;
        public const long BackLeftLegStompAction = 3809110318576291462L;
        public const long BackRightLegStompAction = 1686581443804967567L;
        public const long LungeAndBiteAction = 794392580857765749L;
        public const long Spin360Action = 1962458247790538090L;
        public const long VerticalClawSlapAction = 1772830737890019813L;
        public const long PincerGrabAction = 802567713405074417L;
        public const long TurnLAttackAction = 125076646671197949L;
        public const long TurnRAttackAction = 3036194589815361189L;
        public const long WingAirBlastAction = 4217763657020719179L;
        public const long WingSlamAoeAction = 3740804036365091952L;
        public const long GapCloserAction = 3177680801189427595L;
        public const long ThreeHitComboAction = 2837824614879882739L;
        public const long FrenzyNormalAction = 1369807160476621209L;
        public const long FrenzyProjectileAction = 2410546967307877395L;
        public const long Jump180RepositionAction = 4026959258179393951L;
        public const long SpawnParasitesAction = 2933707980425554764L;
        public const long ScreamAction = 3012697206780692174L;
        public const long JumpBackAction = 4263050813600552260L;

        // 9 body / reaction / turn actions on spiderBatBossDmgResolverData & spiderBatBossMovementData.
        public const long DeathReactionAction = 2256395782506164141L;
        public const long HitReactionFrontHeavyAction = 3349286189233948238L;
        public const long HitReactionBackHeavyAction = 3353442501968707210L;
        public const long HitReactionLeftHeavyAction = 2967842316788148259L;
        public const long HitReactionRightHeavyAction = 723206571410645370L;
        public const long TurnLeft90Action = 2406422212358402087L;
        public const long TurnLeft180Action = 3684617267221521177L;
        public const long TurnRight90Action = 2114721745363404284L;
        public const long TurnRight180Action = 413673433297890045L;

        // ---- Shipped Bat Parasite & Donor GUIDs ----
        public const long StrippedBatParasiteData = 2082453292890251050L;
        public const long StrippedScreamMinion = 64114430064722272L;
        public const long StrippedScreamSpawnAction = 554568190610494349L;
        public const long WormSpitAttackCarrier = 3987006622519707575L;
        public const long DonorNpcPlaguedBoomerWorm = 818891330687628874L;
        public const long DonorPlaguedBoomerWormData = 1958891916276378474L;
        public const long DonorPlaguedBoomerWormAi = 534919959677132315L;
        public const long ParasiteSpawnAAction = 857999844733945635L;
        public const long ParasiteSpawnBAction = 1353650312592651508L;
        public const long ParasiteSpawnCAction = 3723714748005603588L;
        public const long ParasiteSpawnFromCeilingAction = 3131466411500062908L;

        // ---- Private DynamicAssetDB GUIDs (top 2 bits == 3, ASCII 'T175') ----
        public const long PrivateBossNpcGuid = unchecked((long)0xC000543137350001UL);
        public const long PrivateBossAiGuid = unchecked((long)0xC000543137350002UL);
        public const long PrivateFrenzyProjectileActionGuid = unchecked((long)0xC000543137350005UL);
        public const long PrivatePincerGrabActionGuid = unchecked((long)0xC000543137350006UL);
        public const long PrivateParasiteNpcGuid = unchecked((long)0xC000543137350011UL);
        public const long PrivateParasiteEntityDataGuid = unchecked((long)0xC000543137350012UL);
        public const long PrivateParasiteAiGuid = unchecked((long)0xC000543137350013UL);
        public const long PrivateFallingProjectileDataGuid = unchecked((long)0xC000543137350014UL);
        public const ulong PrivateGuidPrefixMask = 0xFFFFFFFFFFFF0000UL;
        public const ulong PrivateGuidPrefixValue = 0xC000543137350000UL;

        public static readonly long[] AllPrivateDynamicGuids =
        {
            PrivateBossNpcGuid,
            PrivateBossAiGuid,
            PrivateFrenzyProjectileActionGuid,
            PrivatePincerGrabActionGuid,
            PrivateParasiteNpcGuid,
            PrivateParasiteEntityDataGuid,
            PrivateParasiteAiGuid,
            PrivateFallingProjectileDataGuid,
        };

        public static readonly long[] AllAiActionGuids =
        {
            ClawSwipeRightAction,
            BackLeftLegStompAction,
            BackRightLegStompAction,
            LungeAndBiteAction,
            Spin360Action,
            VerticalClawSlapAction,
            PincerGrabAction,
            TurnLAttackAction,
            TurnRAttackAction,
            WingAirBlastAction,
            WingSlamAoeAction,
            GapCloserAction,
            ThreeHitComboAction,
            FrenzyNormalAction,
            FrenzyProjectileAction,
            Jump180RepositionAction,
            SpawnParasitesAction,
            ScreamAction,
            JumpBackAction,
        };

        public static readonly long[] AllBodyReactionActionGuids =
        {
            DeathReactionAction,
            HitReactionFrontHeavyAction,
            HitReactionBackHeavyAction,
            HitReactionLeftHeavyAction,
            HitReactionRightHeavyAction,
            TurnLeft90Action,
            TurnLeft180Action,
            TurnRight90Action,
            TurnRight180Action,
        };

        private static readonly Dictionary<long, MoveInfo> MovesByGuid = new()
        {
            // 19 AI actions (shipped GUIDs)
            [ClawSwipeRightAction] = new("claw_swipe_right", "Claw Swipe Right", FeatureProvenance.Native, false),
            [BackLeftLegStompAction] = new("back_left_leg_stomp", "Back Left Leg Stomp", FeatureProvenance.NativeBugFix, false),
            [BackRightLegStompAction] = new("back_right_leg_stomp", "Back Right Leg Stomp", FeatureProvenance.Native, false),
            [LungeAndBiteAction] = new("lunge_and_bite", "Lunge & Bite", FeatureProvenance.Native, false),
            [Spin360Action] = new("spin_360", "360 Spin Attack", FeatureProvenance.Native, false),
            [VerticalClawSlapAction] = new("vertical_claw_slap", "Vertical Claw Slap", FeatureProvenance.Native, false),
            [PincerGrabAction] = new("pincer_grab", "Pincer Grab", FeatureProvenance.Native, false),
            [TurnLAttackAction] = new("turn_attack_l", "Turn Attack Left", FeatureProvenance.Native, false),
            [TurnRAttackAction] = new("turn_attack_r", "Turn Attack Right", FeatureProvenance.Native, false),
            [WingAirBlastAction] = new("wing_air_blast", "Wing Air Blast", FeatureProvenance.Native, false),
            [WingSlamAoeAction] = new("wing_slam_aoe", "Wing Slam AOE", FeatureProvenance.Native, false),
            [GapCloserAction] = new("gap_closer", "Gap Closer", FeatureProvenance.Native, false),
            [ThreeHitComboAction] = new("three_hit_combo", "3-Hit Combo", FeatureProvenance.Native, false),
            [FrenzyNormalAction] = new("frenzy_360", "360 Frenzy", FeatureProvenance.Native, false),
            [FrenzyProjectileAction] = new("frenzy_360_projectile", "360 Frenzy (Falling Projectiles)", FeatureProvenance.Native, false),
            [Jump180RepositionAction] = new("jump_180_reposition", "Jump 180 Reposition", FeatureProvenance.Native, false),
            [SpawnParasitesAction] = new("spawn_parasites", "Abdominal Egg-Laying", FeatureProvenance.ModCompletion, true),
            [ScreamAction] = new("scream_summon", "Scream Summon", FeatureProvenance.ModSubstitution, true),
            [JumpBackAction] = new("jump_back", "Jump Back", FeatureProvenance.RestoredNativeAsset, false),

            // Private cloned AI actions (for zero regression on friendly spider_bat)
            [PrivateFrenzyProjectileActionGuid] = new("frenzy_360_projectile", "360 Frenzy (Falling Projectiles)", FeatureProvenance.NativeBugFix, false),
            [PrivatePincerGrabActionGuid] = new("pincer_grab", "Pincer Grab", FeatureProvenance.ModCompletion, false),

            // 9 body / hit / turn reactions
            [DeathReactionAction] = new("death", "Death Reaction", FeatureProvenance.Native, false),
            [HitReactionFrontHeavyAction] = new("hit_front_heavy", "Heavy Hit Reaction (Front)", FeatureProvenance.Native, false),
            [HitReactionBackHeavyAction] = new("hit_back_heavy", "Heavy Hit Reaction (Back)", FeatureProvenance.Native, false),
            [HitReactionLeftHeavyAction] = new("hit_left_heavy", "Heavy Hit Reaction (Left)", FeatureProvenance.Native, false),
            [HitReactionRightHeavyAction] = new("hit_right_heavy", "Heavy Hit Reaction (Right)", FeatureProvenance.Native, false),
            [TurnLeft90Action] = new("turn_l_90", "Turn Left 90", FeatureProvenance.Native, false),
            [TurnLeft180Action] = new("turn_l_180", "Turn Left 180", FeatureProvenance.Native, false),
            [TurnRight90Action] = new("turn_r_90", "Turn Right 90", FeatureProvenance.Native, false),
            [TurnRight180Action] = new("turn_r_180", "Turn Right 180", FeatureProvenance.Native, false),

            // Ground movement (idle + native walk)
            [GroundMovement] = new("ground_movement", "Ground Movement (Idle/Walk)", FeatureProvenance.Native, false),
        };

        public static bool IsPrivateDynamicGuid(long guid) =>
            ((ulong)guid & PrivateGuidPrefixMask) == PrivateGuidPrefixValue;

        public static bool ValidateHealthComponentOffsets(int amountOffset, int maxAmountOffset) =>
            amountOffset == HealthAmountOffset && maxAmountOffset == HealthMaxAmountOffset;

        public static bool IsHostileEncounterBossNpc(long npcGuid) => npcGuid == PrivateBossNpcGuid;

        public static string ResolveBossDisplayName(bool useEnglish) =>
            useEnglish ? BossDisplayNameEn : BossDisplayNameZh;

        public static long FlipYaw180Raw(long yawRaw) =>
            (((yawRaw + PiRaw) % TwoPiRaw) + TwoPiRaw) % TwoPiRaw;

        public static void WorldOffsetToLocalOffset(
            double worldDx,
            double worldDz,
            double bossYawRad,
            out double localX,
            out double localZ)
        {
            if (!double.IsFinite(worldDx) || !double.IsFinite(worldDz) || !double.IsFinite(bossYawRad))
            {
                localX = 0.0;
                localZ = 0.0;
                return;
            }

            double cos = Math.Cos(bossYawRad);
            double sin = Math.Sin(bossYawRad);
            localX = worldDx * cos - worldDz * sin;
            localZ = worldDx * sin + worldDz * cos;
        }

        public static long GetEggLaySpawnActionGuid(int spawnIndex)
        {
            int mod = ((spawnIndex % 3) + 3) % 3;
            return mod switch
            {
                1 => ParasiteSpawnBAction,
                2 => ParasiteSpawnCAction,
                _ => ParasiteSpawnAAction,
            };
        }

        public static long ResolveShippedActionGuid(long actionGuid) => actionGuid switch
        {
            PrivateFrenzyProjectileActionGuid => FrenzyProjectileAction,
            PrivatePincerGrabActionGuid => PincerGrabAction,
            _ => actionGuid,
        };

        public static string FormatProvenanceTag(FeatureProvenance provenance) => provenance switch
        {
            FeatureProvenance.Native => "NATIVE",
            FeatureProvenance.RestoredNativeAsset => "RESTORED_NATIVE_ASSET",
            FeatureProvenance.NativeBugFix => "NATIVE_BUG_FIX",
            FeatureProvenance.ModCompletion => "MOD_COMPLETION",
            FeatureProvenance.ModSubstitution => "MOD_SUBSTITUTION",
            _ => "NATIVE",
        };

        public static (string Key, string DisplayName, FeatureProvenance Provenance, bool IsSummon) GetMoveInfo(long actionGuid)
        {
            if (MovesByGuid.TryGetValue(actionGuid, out var info))
                return (info.Key, info.DisplayName, info.Provenance, info.IsSummon);
            return ("unknown_" + actionGuid.ToString(CultureInfo.InvariantCulture), "Unknown Action", FeatureProvenance.Native, false);
        }
    }

    public enum EncounterState
    {
        Idle = 0,
        Spawning = 1,
        Active = 2,
        Victory = 3,
        PlayerDefeated = 4,
        Disengaged = 5,
        Aborted = 6,
    }

    public enum EncounterOwnershipMode
    {
        None = 0,
        StandaloneF7 = 1,
        ExternalScene = 2,
    }

    public enum EncounterTransition
    {
        None = 0,
        VictorySettleReward = 1,
        CleanupPlayerDefeated = 2,
        CleanupDisengaged = 3,
    }

    /// <summary>
    /// Pure-logic encounter lifecycle and single-settlement reward state machine.
    /// Hard invariant: VictorySettleReward fires at most once per EncounterId, strictly from Active,
    /// strictly on a verified frame when boss dies while hero is alive and boss was not culled.
    /// </summary>
    public sealed class WingedMotherEncounterStateMachine
    {
        public EncounterState State { get; private set; } = EncounterState.Idle;
        public EncounterOwnershipMode OwnershipMode { get; private set; } = EncounterOwnershipMode.None;
        public int EncounterId { get; private set; }
        public ulong BossEntityRaw { get; private set; }
        public bool RewardSettled { get; private set; }
        public int RoundCount { get; private set; }
        public int StartFrame { get; private set; } = -1;
        public string EndReason { get; private set; } = "";

        public bool IsBusy => State == EncounterState.Spawning || State == EncounterState.Active;
        public bool NeedsCleanup => State is EncounterState.Victory or EncounterState.PlayerDefeated or EncounterState.Disengaged or EncounterState.Aborted;

        public bool TryBeginStart(
            bool isOfflineSolo,
            bool assetsReady,
            bool heroValid,
            bool inCrucible,
            bool inRealBossBattle,
            out string rejectReason)
        {
            if (!isOfflineSolo) { rejectReason = "not-offline-solo"; return false; }
            if (!assetsReady) { rejectReason = "assets-not-ready"; return false; }
            if (!heroValid) { rejectReason = "hero-not-ready"; return false; }
            if (inCrucible) { rejectReason = "in-crucible"; return false; }
            if (inRealBossBattle) { rejectReason = "in-real-boss-battle"; return false; }
            if (State == EncounterState.Spawning || State == EncounterState.Active)
            {
                rejectReason = "encounter-already-active";
                return false;
            }
            if (NeedsCleanup)
            {
                rejectReason = "cleanup-pending";
                return false;
            }

            EncounterId++;
            BossEntityRaw = 0UL;
            RewardSettled = false;
            StartFrame = -1;
            EndReason = "";
            OwnershipMode = EncounterOwnershipMode.StandaloneF7;
            State = EncounterState.Spawning;
            rejectReason = "ok";
            return true;
        }

        public bool TryBeginExternalScene(ulong bossRaw, int frameNum)
        {
            if (bossRaw == 0UL) return false;
            if (State == EncounterState.Active &&
                OwnershipMode == EncounterOwnershipMode.ExternalScene &&
                BossEntityRaw == bossRaw)
            {
                return false;
            }

            EncounterId++;
            BossEntityRaw = bossRaw;
            RewardSettled = true; // Crucible owns victory rewards; F7 copper must never settle on an external scene boss.
            StartFrame = frameNum;
            EndReason = "";
            RoundCount++;
            OwnershipMode = EncounterOwnershipMode.ExternalScene;
            State = EncounterState.Active;
            return true;
        }

        public bool MarkBossSpawned(ulong bossRaw, int frameNum)
        {
            if (State != EncounterState.Spawning || bossRaw == 0UL) return false;
            BossEntityRaw = bossRaw;
            StartFrame = frameNum;
            RoundCount++;
            State = EncounterState.Active;
            return true;
        }

        public void MarkSpawnFailed(string reason)
        {
            if (State != EncounterState.Spawning) return;
            BossEntityRaw = 0UL;
            EndReason = string.IsNullOrWhiteSpace(reason) ? "spawn-failed" : reason;
            OwnershipMode = EncounterOwnershipMode.None;
            State = EncounterState.Idle;
        }

        public EncounterTransition EvaluateActiveTick(
            bool bossAlive,
            bool heroAlive,
            float distanceSq,
            float maxDisengageDist,
            bool heroTeleporting,
            bool bossCulled,
            bool isVerifiedFrame)
        {
            if (State != EncounterState.Active || OwnershipMode != EncounterOwnershipMode.StandaloneF7)
                return EncounterTransition.None;

            if (!heroAlive)
            {
                State = EncounterState.PlayerDefeated;
                EndReason = "player-defeated";
                return EncounterTransition.CleanupPlayerDefeated;
            }

            float maxDist = float.IsFinite(maxDisengageDist) && maxDisengageDist > 1.0f
                ? maxDisengageDist
                : WingedMotherCatalog.DefaultDisengageDistanceMeters;
            bool outOfRange = !float.IsFinite(distanceSq) || distanceSq < 0f || distanceSq > maxDist * maxDist;

            if (heroTeleporting || bossCulled || outOfRange)
            {
                State = EncounterState.Disengaged;
                EndReason = heroTeleporting ? "hero-teleported" : bossCulled ? "boss-culled" : "out-of-range";
                return EncounterTransition.CleanupDisengaged;
            }

            if (!bossAlive)
            {
                if (!isVerifiedFrame || RewardSettled)
                    return EncounterTransition.None;

                RewardSettled = true;
                State = EncounterState.Victory;
                EndReason = "boss-defeated";
                return EncounterTransition.VictorySettleReward;
            }

            return EncounterTransition.None;
        }

        public bool RequestAbort(string reason = "manual-abort")
        {
            if (State != EncounterState.Spawning && State != EncounterState.Active)
                return false;
            State = EncounterState.Aborted;
            EndReason = string.IsNullOrWhiteSpace(reason) ? "manual-abort" : reason;
            return true;
        }

        public void CompleteCleanup()
        {
            BossEntityRaw = 0UL;
            OwnershipMode = EncounterOwnershipMode.None;
            State = EncounterState.Idle;
        }

        public void ResetAll()
        {
            State = EncounterState.Idle;
            OwnershipMode = EncounterOwnershipMode.None;
            EncounterId = 0;
            BossEntityRaw = 0UL;
            RewardSettled = false;
            RoundCount = 0;
            StartFrame = -1;
            EndReason = "";
        }
    }

    /// <summary>
    /// Pure-logic summon eligibility, safe drop height clamping, abdominal egg-laying detach tracking,
    /// and scream summon per-cast/total cap enforcement (with Quantum rollback safety).
    /// </summary>
    public static class WingedMotherSummonPolicy
    {
        public static bool CanSelectSummonGroup(double timeInCombatSec, int liveOwnMinionCount, int maxLiveParasites)
        {
            if (!double.IsFinite(timeInCombatSec)) return false;
            if (timeInCombatSec < WingedMotherCatalog.NativeTimeInCombatThresholdSec) return false;
            if (maxLiveParasites <= 0 || liveOwnMinionCount < 0) return false;
            return liveOwnMinionCount < maxLiveParasites;
        }

        public static float ClampSafeCeilingDropHeight(float configuredHeight, bool donorKillFallZeroed)
        {
            if (!float.IsFinite(configuredHeight))
                return WingedMotherCatalog.DefaultCeilingDropHeight;
            float upper = donorKillFallZeroed
                ? WingedMotherCatalog.ZeroedKillFallMaxCeilingDropHeight
                : WingedMotherCatalog.SafeMaxCeilingDropHeight;
            return Math.Clamp(configuredHeight, WingedMotherCatalog.MinCeilingDropHeight, upper);
        }
    }

    public sealed class EggLayTracker
    {
        private long _trackedActionGuid;
        private int _activeCastId = -1;
        private bool _spawnedThisCast;
        private int _spawnFrame = -1;
        private int _castStartFrame = -1;

        public int ActiveCastId => _activeCastId;
        public bool SpawnedThisCast => _spawnedThisCast;
        public int SpawnFrame => _spawnFrame;

        public bool ShouldTriggerEggLay(
            int castId,
            double prevTimeSec,
            double deltaTimeSec,
            int frameNumber,
            int liveOwnMinionCount,
            int maxLiveParasites,
            int perCastCount,
            out int spawnCount) =>
            ShouldTriggerEggLay(
                castId,
                prevTimeSec,
                deltaTimeSec,
                frameNumber,
                liveOwnMinionCount,
                maxLiveParasites,
                perCastCount,
                out spawnCount,
                out _);

        public bool ShouldTriggerEggLay(
            int castId,
            double prevTimeSec,
            double deltaTimeSec,
            int frameNumber,
            int liveOwnMinionCount,
            int maxLiveParasites,
            int perCastCount,
            out int spawnCount,
            out bool skippedAtCap)
        {
            spawnCount = 0;
            skippedAtCap = false;
            if (castId < 0 || !double.IsFinite(prevTimeSec) || prevTimeSec < 0.0 ||
                !double.IsFinite(deltaTimeSec) || deltaTimeSec <= 0.0 || liveOwnMinionCount < 0)
            {
                return false;
            }

            if (_trackedActionGuid != WingedMotherCatalog.SpawnParasitesAction || castId != _activeCastId)
            {
                _trackedActionGuid = WingedMotherCatalog.SpawnParasitesAction;
                _activeCastId = castId;
                _spawnedThisCast = false;
                _spawnFrame = -1;
                _castStartFrame = frameNumber;
            }
            else
            {
                if (_spawnedThisCast && frameNumber <= _spawnFrame)
                {
                    // Quantum rollback re-simulating at or before the spawn frame.
                    _spawnedThisCast = false;
                    _spawnFrame = -1;
                }
                if (_castStartFrame < 0 || frameNumber < _castStartFrame)
                    _castStartFrame = frameNumber;
            }

            if (_spawnedThisCast)
                return false;

            double nextTimeSec = prevTimeSec + deltaTimeSec;
            if (!(prevTimeSec < WingedMotherCatalog.EggLayDetachTimeSec && nextTimeSec >= WingedMotherCatalog.EggLayDetachTimeSec))
                return false;

            _spawnedThisCast = true;
            _spawnFrame = frameNumber;

            int remaining = maxLiveParasites - liveOwnMinionCount;
            if (maxLiveParasites > 0 && perCastCount > 0 && remaining <= 0)
            {
                skippedAtCap = true;
                return false;
            }

            if (remaining <= 0 || perCastCount <= 0)
                return false;

            spawnCount = Math.Min(perCastCount, remaining);
            return spawnCount > 0;
        }

        /// <summary>
        /// Verified-frame action transition notification.
        /// Ignores stale verified transitions strictly older than the frame where the tracked predicted cast started
        /// (<c>frameNumber &lt; _castStartFrame</c>), while still reporting genuine verified rollback interruptions
        /// occurring at or after <c>_castStartFrame</c>.
        /// </summary>
        public bool NotifyActionChanged(long newActionGuid, int newCastId, double prevActionTimeSec, int frameNumber = int.MaxValue)
        {
            if (_castStartFrame >= 0 && frameNumber < _castStartFrame)
                return false;

            bool wasEggLay = _trackedActionGuid == WingedMotherCatalog.SpawnParasitesAction && _activeCastId >= 0;
            bool changed = newActionGuid != _trackedActionGuid || newCastId != _activeCastId;
            bool effectiveSpawned = _spawnedThisCast && (frameNumber == int.MaxValue || frameNumber > _spawnFrame);
            bool interruptedBeforeDetach = wasEggLay && changed && !effectiveSpawned &&
                double.IsFinite(prevActionTimeSec) && prevActionTimeSec >= 0.0 &&
                prevActionTimeSec < WingedMotherCatalog.EggLayDetachTimeSec;

            if (changed)
            {
                _trackedActionGuid = newActionGuid;
                _activeCastId = newActionGuid == WingedMotherCatalog.SpawnParasitesAction ? newCastId : -1;
                _spawnedThisCast = false;
                _spawnFrame = -1;
                _castStartFrame = newActionGuid == WingedMotherCatalog.SpawnParasitesAction && frameNumber != int.MaxValue
                    ? frameNumber
                    : -1;
            }

            return interruptedBeforeDetach;
        }

        public void Reset()
        {
            _trackedActionGuid = 0L;
            _activeCastId = -1;
            _spawnedThisCast = false;
            _spawnFrame = -1;
            _castStartFrame = -1;
        }
    }

    public sealed class ScreamTracker
    {
        private int _activeCastId = -1;
        private readonly List<int> _spawnFrames = new(4);

        public int ActiveCastId => _activeCastId;
        public int SpawnedThisCast => _spawnFrames.Count;
        public int LastSpawnFrame => _spawnFrames.Count > 0 ? _spawnFrames[_spawnFrames.Count - 1] : -1;

        public bool CanConsumeScreamSpawn(
            int castId,
            int frameNumber,
            int liveOwnMinionCount,
            int maxLiveParasites,
            int maxPerCast,
            out string rejectReason)
        {
            if (castId < 0)
            {
                rejectReason = "invalid-cast-id";
                return false;
            }

            if (liveOwnMinionCount < 0)
            {
                rejectReason = "invalid-live-count";
                return false;
            }

            if (castId != _activeCastId)
            {
                _activeCastId = castId;
                _spawnFrames.Clear();
            }
            else
            {
                // Rollback-safe pruning: remove any recorded spawns at or after current frame.
                for (int i = _spawnFrames.Count - 1; i >= 0; --i)
                {
                    if (_spawnFrames[i] >= frameNumber)
                        _spawnFrames.RemoveAt(i);
                }
            }

            if (maxLiveParasites <= 0 || liveOwnMinionCount >= maxLiveParasites)
            {
                rejectReason = "total-cap-reached";
                return false;
            }

            if (maxPerCast <= 0 || _spawnFrames.Count >= maxPerCast)
            {
                rejectReason = "per-cast-cap-reached";
                return false;
            }

            rejectReason = "ok";
            return true;
        }

        public void CommitScreamSpawn(int castId, int frameNumber)
        {
            if (castId < 0)
                return;

            if (castId != _activeCastId)
            {
                _activeCastId = castId;
                _spawnFrames.Clear();
            }
            else
            {
                for (int i = _spawnFrames.Count - 1; i >= 0; --i)
                {
                    if (_spawnFrames[i] >= frameNumber)
                        _spawnFrames.RemoveAt(i);
                }
            }

            _spawnFrames.Add(frameNumber);
        }

        public bool TryConsumeScreamSpawn(
            int castId,
            int frameNumber,
            int liveOwnMinionCount,
            int maxLiveParasites,
            int maxPerCast,
            out string rejectReason)
        {
            if (!CanConsumeScreamSpawn(castId, frameNumber, liveOwnMinionCount, maxLiveParasites, maxPerCast, out rejectReason))
                return false;

            CommitScreamSpawn(castId, frameNumber);
            return true;
        }

        public void Reset()
        {
            _activeCastId = -1;
            _spawnFrames.Clear();
        }
    }

    /// <summary>
    /// Pure-logic verified-frame tracker detecting mid-cast Scream Summon interruptions
    /// (exiting before ScreamApplyEffectEndSec with 0 spawns committed for that tracked cast).
    /// </summary>
    public sealed class ScreamInterruptTracker
    {
        private int _trackedCastId = -1;
        private double _lastTimeSec;
        private int _lastSpawnedCount;

        public int TrackedCastId => _trackedCastId;
        public int ActiveCastId => _trackedCastId;

        public void ObserveVerifiedAction(
            long actionGuid,
            int castId,
            double actionTimeSec,
            int spawnedCountForTrackedCast,
            out bool wasInterrupted)
        {
            wasInterrupted = false;
            bool isScream = actionGuid == WingedMotherCatalog.ScreamAction && castId >= 0;
            bool hadTracked = _trackedCastId >= 0;
            int clampedTrackedSpawns = Math.Max(0, spawnedCountForTrackedCast);

            if (hadTracked)
            {
                int finalTrackedSpawns = Math.Max(_lastSpawnedCount, clampedTrackedSpawns);
                if (!isScream || castId != _trackedCastId)
                {
                    if (finalTrackedSpawns == 0 &&
                        double.IsFinite(_lastTimeSec) &&
                        _lastTimeSec >= 0.0 &&
                        _lastTimeSec < WingedMotherCatalog.ScreamApplyEffectEndSec)
                    {
                        wasInterrupted = true;
                    }

                    _trackedCastId = -1;
                    _lastTimeSec = 0.0;
                    _lastSpawnedCount = 0;
                }
                else
                {
                    _lastSpawnedCount = finalTrackedSpawns;
                    if (double.IsFinite(actionTimeSec) && actionTimeSec >= 0.0)
                        _lastTimeSec = actionTimeSec;
                    return;
                }
            }

            if (isScream)
            {
                _trackedCastId = castId;
                _lastTimeSec = double.IsFinite(actionTimeSec) && actionTimeSec >= 0.0 ? actionTimeSec : 0.0;
                // On direct Scream A -> Scream B transition, spawnedCountForTrackedCast belonged to A, never B.
                _lastSpawnedCount = hadTracked ? 0 : clampedTrackedSpawns;
            }
        }

        public void Reset()
        {
            _trackedCastId = -1;
            _lastTimeSec = 0.0;
            _lastSpawnedCount = 0;
        }
    }

    /// <summary>
    /// Verified live Character-bank creature-only Wwise event cues for all 30 silent Winged Mother
    /// animations (including walk, since GenericMovementSoundsHandler never emits native footsteps;
    /// all marked FeatureProvenance.ModSubstitution; 0 humanoid-contaminated containers, 122-take RMS
    /// &amp; GLB kinematics verified).
    /// </summary>
    public static class WingedMotherAudioCatalog
    {
        // Verified Character-bank Wwise Event IDs (build 22928553 SoundbanksInfo.json + HIRC audit; all hum=0).
        // Aligned to the 1.600s idle clip and 2.333s walk clip on spiderBatBossAttackView.
        public const float IdleLoopPeriodSec = 1.600f;
        public const float WalkLoopPeriodSec = 2.333f;
        public const uint EvWingFlapSoft = 1652764965u;
        public const uint EvWingSpin = 1069022904u;
        public const uint EvClaw = 640889926u;
        public const uint EvTakeOff1 = 4037170992u;
        public const uint EvTakeOff2 = 4037170995u;
        public const uint EvWingFlap = 3220663953u;
        public const uint EvLandLarge = 1300785663u;
        public const uint EvVoxSwingShort = 743436529u;   // wingedBroodBerserkerVoxSwingShort (creature-only)
        public const uint EvKick = 2335841557u;
        public const uint EvVoxDeath = 18641765u;         // wingedBroodBerserkerVoxDeath (creature-only)
        public const uint EvBodyfall = 2734003234u;
        public const uint EvFsWalk = 2347155251u;
        public const uint EvBite = 2450350597u;
        public const uint EvFsJump = 931533340u;
        public const uint EvIncoming = 4171354211u;
        public const uint EvIncomingLarge = 655323128u;
        public const uint EvWingFlapBig = 1698234594u;
        public const uint EvDivebomb = 1376844581u;
        public const uint EvVoxRoar = 1870027125u;        // wingedBroodBerserkerVoxRoar (creature-only)
        public const uint EvPoisonScream = 1574257446u;

        private static AudioCue Sub(int atMs, uint id, string name) =>
            new(atMs, id, name, FeatureProvenance.ModSubstitution);

        public static readonly AudioCue[] IdleCues =
        {
            Sub(900, EvWingFlapSoft, "wingedBroodMvmtWingFlapSoft"),
        };

        // spiderBatBossAttackView ships with GenericMovementSoundsHandler (no footstep playback) and
        // a methodless SurfaceInfoBasedSoundProvider, so walk footsteps must be scheduled over the 2.333s loop.
        public static readonly AudioCue[] WalkCues =
        {
            Sub(20, EvFsWalk, "wingedBroodMvmtFSWalk"),
            Sub(900, EvFsWalk, "wingedBroodMvmtFSWalk"),
            Sub(1190, EvFsWalk, "wingedBroodMvmtFSWalk"),
            Sub(1460, EvFsWalk, "wingedBroodMvmtFSWalk"),
            Sub(2100, EvFsWalk, "wingedBroodMvmtFSWalk"),
        };

        public static readonly AudioCue[] PincerGrabMissCues =
        {
            Sub(50, EvIncoming, "wingedBroodCombatIncoming"),
        };

        private static readonly AudioCue[] StompAttack360Cues =
        {
            Sub(400, EvVoxRoar, "wingedBroodBerserkerVoxRoar"),
            Sub(947, EvKick, "wingedBroodCombatKick"),
            Sub(1513, EvKick, "wingedBroodCombatKick"),
            Sub(2063, EvKick, "wingedBroodCombatKick"),
            Sub(2430, EvKick, "wingedBroodCombatKick"),
            Sub(3130, EvKick, "wingedBroodCombatKick"),
            Sub(3560, EvLandLarge, "wingedBroodMvmtLandLarge"),
        };

        private static readonly AudioCue[] PincerGrabHitCues =
        {
            Sub(927, EvLandLarge, "wingedBroodMvmtLandLarge"),
            Sub(1133, EvClaw, "wingedBroodCombatClaw"),
            Sub(1857, EvBite, "wingedBroodCombatBite"),
            Sub(3240, EvBite, "wingedBroodCombatBite"),
            Sub(3423, EvBodyfall, "wingedBroodMvmtBodyfall"),
        };

        private static readonly AudioCue[] BackLegStompCues =
        {
            Sub(847, EvKick, "wingedBroodCombatKick"),
            Sub(1263, EvKick, "wingedBroodCombatKick"),
            Sub(1863, EvKick, "wingedBroodCombatKick"),
        };

        private static readonly Dictionary<long, AudioCue[]> CuesByActionGuid = new()
        {
            // Ground movement (walk uses WalkCues over 2.333s loop; idle uses GetGroundMovementCues(isMoving: false))
            [WingedMotherCatalog.GroundMovement] = WalkCues,

            [WingedMotherCatalog.Spin360Action] = new[]
            {
                Sub(633, EvWingSpin, "wingedBroodMvmtWingSpin"),
                Sub(1083, EvClaw, "wingedBroodCombatClaw"),
            },
            [WingedMotherCatalog.Jump180RepositionAction] = new[]
            {
                Sub(313, EvTakeOff1, "wingedBroodMvmtTakeOff1"),
                Sub(1583, EvWingFlap, "wingedBroodMvmtWingFlap"),
                Sub(2243, EvLandLarge, "wingedBroodMvmtLandLarge"),
            },
            [WingedMotherCatalog.JumpBackAction] = new[]
            {
                Sub(313, EvTakeOff1, "wingedBroodMvmtTakeOff1"),
                Sub(1583, EvWingFlap, "wingedBroodMvmtWingFlap"),
                Sub(2077, EvLandLarge, "wingedBroodMvmtLandLarge"),
            },
            [WingedMotherCatalog.ClawSwipeRightAction] = new[]
            {
                Sub(933, EvVoxSwingShort, "wingedBroodBerserkerVoxSwingShort"),
                Sub(983, EvClaw, "wingedBroodCombatClaw"),
            },
            [WingedMotherCatalog.BackLeftLegStompAction] = BackLegStompCues,
            [WingedMotherCatalog.BackRightLegStompAction] = BackLegStompCues,
            [WingedMotherCatalog.DeathReactionAction] = new[]
            {
                Sub(0, EvVoxDeath, "wingedBroodBerserkerVoxDeath"),
                Sub(657, EvBodyfall, "wingedBroodMvmtBodyfall"),
            },
            // Heavy hit reactions keep recovery footfall only (wingedBroodVoxHitReactLarge plays death cries).
            [WingedMotherCatalog.HitReactionBackHeavyAction] = new[]
            {
                Sub(150, EvFsWalk, "wingedBroodMvmtFSWalk"),
            },
            [WingedMotherCatalog.HitReactionFrontHeavyAction] = new[]
            {
                Sub(167, EvFsWalk, "wingedBroodMvmtFSWalk"),
            },
            [WingedMotherCatalog.HitReactionLeftHeavyAction] = new[]
            {
                Sub(267, EvFsWalk, "wingedBroodMvmtFSWalk"),
            },
            [WingedMotherCatalog.HitReactionRightHeavyAction] = new[]
            {
                Sub(283, EvFsWalk, "wingedBroodMvmtFSWalk"),
            },
            [WingedMotherCatalog.TurnLeft180Action] = new[] { Sub(383, EvFsWalk, "wingedBroodMvmtFSWalk") },
            [WingedMotherCatalog.TurnLeft90Action] = new[] { Sub(800, EvFsWalk, "wingedBroodMvmtFSWalk") },
            [WingedMotherCatalog.TurnRight180Action] = new[] { Sub(383, EvFsWalk, "wingedBroodMvmtFSWalk") },
            [WingedMotherCatalog.TurnRight90Action] = new[] { Sub(800, EvFsWalk, "wingedBroodMvmtFSWalk") },
            [WingedMotherCatalog.LungeAndBiteAction] = new[]
            {
                Sub(300, EvVoxSwingShort, "wingedBroodBerserkerVoxSwingShort"),
                Sub(607, EvBite, "wingedBroodCombatBite"),
            },
            [WingedMotherCatalog.VerticalClawSlapAction] = new[]
            {
                Sub(843, EvLandLarge, "wingedBroodMvmtLandLarge"),
                Sub(983, EvClaw, "wingedBroodCombatClaw"),
            },
            [WingedMotherCatalog.PincerGrabAction] = PincerGrabHitCues,
            [WingedMotherCatalog.PrivatePincerGrabActionGuid] = PincerGrabHitCues,
            [WingedMotherCatalog.TurnLAttackAction] = new[]
            {
                Sub(633, EvWingSpin, "wingedBroodMvmtWingSpin"),
                Sub(1217, EvClaw, "wingedBroodCombatClaw"),
            },
            [WingedMotherCatalog.TurnRAttackAction] = new[]
            {
                Sub(633, EvWingSpin, "wingedBroodMvmtWingSpin"),
                Sub(983, EvClaw, "wingedBroodCombatClaw"),
            },
            [WingedMotherCatalog.WingAirBlastAction] = new[]
            {
                Sub(1470, EvIncomingLarge, "wingedBroodCombatIncomingLarge"),
                Sub(1750, EvWingFlapBig, "wingedBroodBerserkerMvmtWingFlapBig"),
            },
            [WingedMotherCatalog.WingSlamAoeAction] = new[]
            {
                Sub(793, EvTakeOff2, "wingedBroodMvmtTakeOff2"),
                Sub(2160, EvLandLarge, "wingedBroodMvmtLandLarge"),
                Sub(3373, EvBodyfall, "wingedBroodMvmtBodyfall"),
            },
            [WingedMotherCatalog.GapCloserAction] = new[]
            {
                Sub(897, EvTakeOff1, "wingedBroodMvmtTakeOff1"),
                Sub(1800, EvDivebomb, "wingedBroodCombatDivebomb"),
                Sub(2560, EvLandLarge, "wingedBroodMvmtLandLarge"),
            },
            [WingedMotherCatalog.ThreeHitComboAction] = new[]
            {
                Sub(1333, EvClaw, "wingedBroodCombatClaw"),
                Sub(2083, EvClaw, "wingedBroodCombatClaw"),
                Sub(3080, EvKick, "wingedBroodCombatKick"),
            },
            [WingedMotherCatalog.FrenzyNormalAction] = StompAttack360Cues,
            [WingedMotherCatalog.FrenzyProjectileAction] = StompAttack360Cues,
            [WingedMotherCatalog.PrivateFrenzyProjectileActionGuid] = StompAttack360Cues,
            [WingedMotherCatalog.SpawnParasitesAction] = new[]
            {
                Sub(750, EvWingFlapSoft, "wingedBroodMvmtWingFlapSoft"),
                Sub(1417, EvWingFlap, "wingedBroodMvmtWingFlap"),
                Sub(2100, EvWingFlapSoft, "wingedBroodMvmtWingFlapSoft"),
                Sub(2817, EvVoxRoar, "wingedBroodBerserkerVoxRoar"),
                Sub(4470, EvIncomingLarge, "wingedBroodCombatIncomingLarge"),
                Sub(4650, EvWingFlapBig, "wingedBroodBerserkerMvmtWingFlapBig"),
            },
            [WingedMotherCatalog.ScreamAction] = new[]
            {
                Sub(767, EvPoisonScream, "wingedBroodBerserkerVoxPoisonScream"),
            },
        };

        public static bool TryGetCues(long actionGuid, out AudioCue[] cues) =>
            CuesByActionGuid.TryGetValue(actionGuid, out cues);

        public static AudioCue[] GetGroundMovementCues(bool isMoving) =>
            isMoving ? WalkCues : IdleCues;
    }

    /// <summary>
    /// Fires each scheduled AudioCue at most once per (actionGuid, castKey) cycle,
    /// resetting cleanly on action/cast change or loop wrap (e.g. idle).
    /// </summary>
    public sealed class WingedMotherAudioScheduler
    {
        private long _lastActionGuid;
        private int _lastCastKey;
        private float _lastTimeSec = -1f;
        private uint _firedMask;

        public void Advance(long actionGuid, int castKey, float actionTimeSec, List<AudioCue> dueCues)
        {
            if (dueCues == null) return;
            dueCues.Clear();
            if (!WingedMotherAudioCatalog.TryGetCues(actionGuid, out var cues) || cues == null || cues.Length == 0)
            {
                UpdateCursor(actionGuid, castKey, actionTimeSec);
                return;
            }
            AdvanceWithCues(actionGuid, castKey, actionTimeSec, cues, dueCues);
        }

        public void AdvanceWithCues(long actionGuid, int castKey, float actionTimeSec, AudioCue[] cues, List<AudioCue> dueCues)
        {
            if (dueCues == null) return;
            dueCues.Clear();
            if (!float.IsFinite(actionTimeSec) || actionTimeSec < 0f) return;

            bool reset = actionGuid != _lastActionGuid || castKey != _lastCastKey ||
                (_lastTimeSec >= 0f && actionTimeSec + 0.05f < _lastTimeSec);
            if (reset)
            {
                _lastActionGuid = actionGuid;
                _lastCastKey = castKey;
                _firedMask = 0u;
            }

            _lastTimeSec = actionTimeSec;
            if (cues == null || cues.Length == 0) return;

            int count = Math.Min(cues.Length, 32);
            for (int i = 0; i < count; ++i)
            {
                uint bit = 1u << i;
                if ((_firedMask & bit) != 0u) continue;
                if (actionTimeSec >= cues[i].AtSec)
                {
                    _firedMask |= bit;
                    dueCues.Add(cues[i]);
                }
            }
        }

        public void Reset()
        {
            _lastActionGuid = 0L;
            _lastCastKey = 0;
            _lastTimeSec = -1f;
            _firedMask = 0u;
        }

        private void UpdateCursor(long actionGuid, int castKey, float actionTimeSec)
        {
            if (actionGuid != _lastActionGuid || castKey != _lastCastKey)
            {
                _lastActionGuid = actionGuid;
                _lastCastKey = castKey;
                _firedMask = 0u;
            }
            _lastTimeSec = float.IsFinite(actionTimeSec) ? actionTimeSec : -1f;
        }
    }

    /// <summary>
    /// Pure-logic hysteresis filter classifying Winged Mother's GroundMovement into walk vs idle.
    /// Prevents false frame-1 walk footsteps after displacement attacks (by resetting on non-GroundMovement)
    /// and prevents rapid WalkAudioKey &lt;-&gt; GroundMovement oscillation around a single speed threshold.
    /// </summary>
    public sealed class WingedMotherGroundMotionTracker
    {
        public const float DefaultEnterWalkSpeedMetersPerSec = 0.40f;
        public const float DefaultExitWalkSpeedMetersPerSec = 0.20f;
        public const float DefaultSampleIntervalSec = 0.05f;

        private readonly float _enterSpeedSq;
        private readonly float _exitSpeedSq;
        private readonly float _sampleIntervalSec;

        private bool _hasSample;
        private bool _isMoving;
        private float _lastX;
        private float _lastZ;
        private float _accumDt;

        public bool IsMoving => _isMoving;

        public WingedMotherGroundMotionTracker(
            float enterWalkSpeed = DefaultEnterWalkSpeedMetersPerSec,
            float exitWalkSpeed = DefaultExitWalkSpeedMetersPerSec,
            float sampleIntervalSec = DefaultSampleIntervalSec)
        {
            float safeEnter = float.IsFinite(enterWalkSpeed) && enterWalkSpeed > 0f
                ? enterWalkSpeed
                : DefaultEnterWalkSpeedMetersPerSec;
            float safeExit = float.IsFinite(exitWalkSpeed) && exitWalkSpeed >= 0f && exitWalkSpeed <= safeEnter
                ? exitWalkSpeed
                : Math.Min(safeEnter, DefaultExitWalkSpeedMetersPerSec);
            _enterSpeedSq = safeEnter * safeEnter;
            _exitSpeedSq = safeExit * safeExit;
            _sampleIntervalSec = float.IsFinite(sampleIntervalSec) && sampleIntervalSec > 0.001f
                ? sampleIntervalSec
                : DefaultSampleIntervalSec;
        }

        public bool ObserveGroundPosition(float posX, float posZ, float scaledDeltaTimeSec)
        {
            if (!float.IsFinite(posX) || !float.IsFinite(posZ))
                return _isMoving;

            if (!_hasSample)
            {
                _lastX = posX;
                _lastZ = posZ;
                _accumDt = 0f;
                _isMoving = false;
                _hasSample = true;
                return false;
            }

            if (!float.IsFinite(scaledDeltaTimeSec) || scaledDeltaTimeSec <= 0f)
                return _isMoving;

            _accumDt += scaledDeltaTimeSec;
            if (_accumDt < _sampleIntervalSec)
                return _isMoving;

            float dx = posX - _lastX;
            float dz = posZ - _lastZ;
            float speedSq = (dx * dx + dz * dz) / (_accumDt * _accumDt);
            _lastX = posX;
            _lastZ = posZ;
            _accumDt = 0f;

            if (!float.IsFinite(speedSq))
                return _isMoving;

            if (_isMoving)
            {
                if (speedSq < _exitSpeedSq)
                    _isMoving = false;
            }
            else
            {
                if (speedSq > _enterSpeedSq)
                    _isMoving = true;
            }

            return _isMoving;
        }

        public void Reset()
        {
            _hasSample = false;
            _isMoving = false;
            _lastX = 0f;
            _lastZ = 0f;
            _accumDt = 0f;
        }
    }

    public enum HotkeyCommand
    {
        None = 0,
        StartOrRetry = 1,
        Abort = 2,
    }

    /// <summary>
    /// Focus-gated, strict modifier-isolated, edge-triggered hotkey parser & detector.
    /// Default F7: bare F7 (!Ctrl &amp;&amp; !Alt &amp;&amp; !Shift) starts/retries; Shift+F7 aborts/cleans up.
    /// </summary>
    public static class WingedMotherHotkeyPolicy
    {
        private static readonly Dictionary<string, (string CanonicalName, int VirtualKey)> NamedKeys =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["F1"] = ("F1", 0x70),
                ["F2"] = ("F2", 0x71),
                ["F3"] = ("F3", 0x72),
                ["F4"] = ("F4", 0x73),
                ["F5"] = ("F5", 0x74),
                ["F6"] = ("F6", 0x75),
                ["F7"] = ("F7", 0x76),
                ["F8"] = ("F8", 0x77),
                ["F9"] = ("F9", 0x78),
                ["F10"] = ("F10", 0x79),
                ["F11"] = ("F11", 0x7A),
                ["F12"] = ("F12", 0x7B),
                ["INSERT"] = ("Insert", 0x2D),
                ["INS"] = ("Insert", 0x2D),
                ["HOME"] = ("Home", 0x24),
                ["END"] = ("End", 0x23),
                ["PAGEUP"] = ("PageUp", 0x21),
                ["PAGEDOWN"] = ("PageDown", 0x22),
                ["PAUSE"] = ("Pause", 0x13),
                ["SCROLLLOCK"] = ("ScrollLock", 0x91),
                ["BACKQUOTE"] = ("Backquote", 0xC0),
                ["TILDE"] = ("Backquote", 0xC0),
                ["NUMPAD0"] = ("Numpad0", 0x60),
                ["NUMPAD1"] = ("Numpad1", 0x61),
                ["NUMPAD2"] = ("Numpad2", 0x62),
                ["NUMPAD3"] = ("Numpad3", 0x63),
                ["NUMPAD4"] = ("Numpad4", 0x64),
                ["NUMPAD5"] = ("Numpad5", 0x65),
                ["NUMPAD6"] = ("Numpad6", 0x66),
                ["NUMPAD7"] = ("Numpad7", 0x67),
                ["NUMPAD8"] = ("Numpad8", 0x68),
                ["NUMPAD9"] = ("Numpad9", 0x69),
            };

        public static bool TryParseVirtualKey(string raw, out string canonicalName, out int virtualKey)
        {
            canonicalName = "";
            virtualKey = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string token = raw.Trim();
            if (NamedKeys.TryGetValue(token, out var named))
            {
                canonicalName = named.CanonicalName;
                virtualKey = named.VirtualKey;
                return true;
            }

            if (token.Length == 1)
            {
                char ch = char.ToUpperInvariant(token[0]);
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9'))
                {
                    canonicalName = ch.ToString();
                    virtualKey = ch;
                    return true;
                }
            }

            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(token.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexVk) &&
                hexVk >= 0x08 && hexVk <= 0xFE)
            {
                canonicalName = "0x" + hexVk.ToString("X2", CultureInfo.InvariantCulture);
                virtualKey = hexVk;
                return true;
            }

            return false;
        }

        public static (string CanonicalName, int VirtualKey, bool UsedFallback) NormalizeHotkey(string raw)
        {
            if (TryParseVirtualKey(raw, out string name, out int vk))
                return (name, vk, false);
            return (WingedMotherCatalog.DefaultHotkeyName, WingedMotherCatalog.DefaultHotkeyVk, true);
        }
    }

    public sealed class WingedMotherHotkeyDetector
    {
        private readonly double _cooldownSec;
        private bool _wasFocused = true;
        private bool _wasKeyDown;
        private double _lastTriggerSec = double.NaN;

        public WingedMotherHotkeyDetector(double cooldownSec = WingedMotherCatalog.DefaultHotkeyCooldownSec)
        {
            _cooldownSec = double.IsFinite(cooldownSec) && cooldownSec >= 0.0
                ? cooldownSec
                : WingedMotherCatalog.DefaultHotkeyCooldownSec;
        }

        public HotkeyCommand Evaluate(bool focused, bool keyDown, bool ctrl, bool alt, bool shift, double nowSec)
        {
            if (!focused)
            {
                _wasFocused = false;
                _wasKeyDown = false;
                return HotkeyCommand.None;
            }

            // On focus/gameplay-input regain while key is already held (e.g. alt-tabbing back or closing a menu),
            // latch the key as down without synthesizing a rising edge.
            if (!_wasFocused)
            {
                _wasFocused = true;
                _wasKeyDown = keyDown;
                return HotkeyCommand.None;
            }

            bool keyRising = keyDown && !_wasKeyDown;
            _wasKeyDown = keyDown;

            if (!keyRising || !double.IsFinite(nowSec))
                return HotkeyCommand.None;

            if (ctrl || alt)
                return HotkeyCommand.None;

            HotkeyCommand candidate = shift ? HotkeyCommand.Abort : HotkeyCommand.StartOrRetry;

            if (!double.IsNaN(_lastTriggerSec) && nowSec >= _lastTriggerSec && (nowSec - _lastTriggerSec) < _cooldownSec)
                return HotkeyCommand.None;

            _lastTriggerSec = nowSec;
            return candidate;
        }

        public void Reset()
        {
            _wasFocused = false;
            _wasKeyDown = false;
            _lastTriggerSec = double.NaN;
        }
    }

    /// <summary>
    /// Pure-logic encounter level floor policy preventing low-danger areas (e.g. Lv 1 Sacrament/Keep)
    /// from spawning a 280 HP Winged Mother against a mid/high-level hero.
    /// </summary>
    public static class WingedMotherScalingPolicy
    {
        public static int ComputeEffectiveEncounterLevel(
            int areaDangerLevel,
            int heroLevel,
            int minLevel = WingedMotherCatalog.MinEncounterLevel,
            int maxLevel = WingedMotherCatalog.MaxEncounterLevel)
        {
            int rawLo = Math.Min(minLevel, maxLevel);
            int rawHi = Math.Max(minLevel, maxLevel);
            int lo = Math.Max(1, rawLo);
            int hi = Math.Max(lo, rawHi);
            int candidate = Math.Max(areaDangerLevel, heroLevel);
            return Math.Clamp(candidate, lo, hi);
        }
    }

    /// <summary>
    /// Pure-logic ring-scatter spacing tracker for 360 Frenzy falling boulders (5..15m ring, >= 3m spacing).
    /// Frame-tagged for deterministic Quantum rollback pruning, bounded to 64 samples per cast,
    /// and reset cleanly on cast change or session reset.
    /// </summary>
    public sealed class FrenzyBoulderScatterPolicy
    {
        public const int MaxRecordedSamples = 64;

        private int _activeCastId = -1;
        private readonly List<(int FrameNumber, double X, double Z)> _samples = new(32);

        public static void PolarToRingOffset(double angleRad, double radiusMeters, out double offsetX, out double offsetZ)
        {
            if (!double.IsFinite(angleRad) || !double.IsFinite(radiusMeters) || radiusMeters < 0.0)
            {
                offsetX = 0.0;
                offsetZ = 0.0;
                return;
            }

            offsetX = Math.Sin(angleRad) * radiusMeters;
            offsetZ = Math.Cos(angleRad) * radiusMeters;
        }

        public void PruneForFrame(int castId, int frameNumber)
        {
            if (castId != _activeCastId)
            {
                _activeCastId = castId;
                _samples.Clear();
                return;
            }

            for (int i = _samples.Count - 1; i >= 0; --i)
            {
                if (_samples[i].FrameNumber >= frameNumber)
                    _samples.RemoveAt(i);
            }
        }

        public bool IsClearOfRecent(
            int castId,
            double x,
            double z,
            double minSpacing = WingedMotherCatalog.FrenzyBoulderMinSpacing)
        {
            if (!double.IsFinite(x) || !double.IsFinite(z) || !double.IsFinite(minSpacing) || minSpacing < 0.0)
                return false;

            if (castId != _activeCastId || _samples.Count == 0)
                return true;

            double minSq = minSpacing * minSpacing;
            for (int i = 0; i < _samples.Count; ++i)
            {
                double dx = x - _samples[i].X;
                double dz = z - _samples[i].Z;
                if (dx * dx + dz * dz < minSq)
                    return false;
            }

            return true;
        }

        public void RecordSample(int castId, double x, double z, int frameNumber = 0)
        {
            if (!double.IsFinite(x) || !double.IsFinite(z))
                return;

            if (castId != _activeCastId)
            {
                _activeCastId = castId;
                _samples.Clear();
            }

            if (_samples.Count >= MaxRecordedSamples)
                _samples.RemoveAt(0);

            _samples.Add((frameNumber, x, z));
        }

        public int GetSampleCountForCast(int castId) =>
            castId == _activeCastId ? _samples.Count : 0;

        public void Reset()
        {
            _activeCastId = -1;
            _samples.Clear();
        }
    }

    /// <summary>
    /// Pure-logic arena spawn geometry and stranded-parasite reclaim policy (Phase 25, Audit F-2/F-3).
    /// </summary>
    public static class WingedMotherPolicy
    {
        public static readonly double[] BossSpawnCandidateAnglesDeg = { 0.0, 45.0, -45.0, 90.0, -90.0, 135.0, -135.0, 180.0 };
        public static readonly double[] BossSpawnCandidateDistances = { 9.0, 6.5, 4.5 };

        public const double MaxParasiteHorizontalDistanceFromBoss = 45.0;
        public const double MaxParasiteDropBelowBossY = 15.0;

        public static void ComputeBossSpawnCandidate(
            double heroX,
            double heroZ,
            double forwardX,
            double forwardZ,
            double angleDeg,
            double distance,
            out double outX,
            out double outZ)
        {
            if (!double.IsFinite(heroX) || !double.IsFinite(heroZ))
            {
                outX = 0.0;
                outZ = 0.0;
                return;
            }

            double nx = 0.0;
            double nz = 1.0;
            if (double.IsFinite(forwardX) && double.IsFinite(forwardZ))
            {
                double lenSq = forwardX * forwardX + forwardZ * forwardZ;
                if (double.IsFinite(lenSq) && lenSq > 1e-12)
                {
                    double invLen = 1.0 / Math.Sqrt(lenSq);
                    nx = forwardX * invLen;
                    nz = forwardZ * invLen;
                }
            }

            double safeAngleRad = double.IsFinite(angleDeg) ? angleDeg * (Math.PI / 180.0) : 0.0;
            double safeDistance = (double.IsFinite(distance) && distance > 0.0) ? distance : 0.0;

            double cos = Math.Cos(safeAngleRad);
            double sin = Math.Sin(safeAngleRad);
            double dirX = nx * cos + nz * sin;
            double dirZ = -nx * sin + nz * cos;

            outX = heroX + dirX * safeDistance;
            outZ = heroZ + dirZ * safeDistance;
        }

        public static bool IsParasiteStranded(
            double bossX,
            double bossY,
            double bossZ,
            double parasiteX,
            double parasiteY,
            double parasiteZ)
        {
            if (!double.IsFinite(bossX) || !double.IsFinite(bossY) || !double.IsFinite(bossZ) ||
                !double.IsFinite(parasiteX) || !double.IsFinite(parasiteY) || !double.IsFinite(parasiteZ))
            {
                return true;
            }

            if ((bossY - parasiteY) > MaxParasiteDropBelowBossY)
                return true;

            double dx = parasiteX - bossX;
            double dz = parasiteZ - bossZ;
            double horizSq = dx * dx + dz * dz;
            return !double.IsFinite(horizSq) ||
                   horizSq > (MaxParasiteHorizontalDistanceFromBoss * MaxParasiteHorizontalDistanceFromBoss);
        }
    }

    public enum SceneAdoptionDecision
    {
        Ignore = 0,
        AdoptPrivateBoss = 1,
        WarnFallbackVanillaBoss = 2,
    }

    public enum ExternalSceneTickAction
    {
        Continue = 0,
        BossDefeatedCleanupMinions = 1,
        EndedCleanupMinions = 2,
    }

    /// <summary>
    /// Pure-BCL snapshot extracted via reflection from <c>CrucibleUnlock.FourthTrialEncounterEventArgs</c>.
    /// </summary>
    public sealed class FourthTrialEncounterPayload
    {
        public object FrameObj { get; }
        public string PresetKey { get; }
        public string EncounterId { get; }
        public long SourcePlaylistGuid { get; }
        public int DonorZoneGuid { get; }
        public long DonorSpawnerNpcGuid { get; }
        public ulong SpawnerEntityRaw { get; }
        public ulong[] MemberEntityRaws { get; }
        public long[] MemberNpcGuids { get; }

        public FourthTrialEncounterPayload(
            object frameObj,
            string presetKey,
            string encounterId,
            long sourcePlaylistGuid,
            int donorZoneGuid,
            long donorSpawnerNpcGuid,
            ulong spawnerEntityRaw,
            ulong[] memberEntityRaws,
            long[] memberNpcGuids)
        {
            FrameObj = frameObj;
            PresetKey = presetKey ?? "";
            EncounterId = encounterId ?? "";
            SourcePlaylistGuid = sourcePlaylistGuid;
            DonorZoneGuid = donorZoneGuid;
            DonorSpawnerNpcGuid = donorSpawnerNpcGuid;
            SpawnerEntityRaw = spawnerEntityRaw;
            MemberEntityRaws = memberEntityRaws ?? Array.Empty<ulong>();
            MemberNpcGuids = memberNpcGuids ?? Array.Empty<long>();
        }
    }

    /// <summary>
    /// Pure-logic Fourth Trial Floor 1 scene-boss adoption, lifecycle, audio gating, and parasite level matching policy.
    /// Zero Unity, IL2CPP, Harmony, or CrucibleUnlock assembly dependencies.
    /// </summary>
    public static class WingedMotherFourthTrialPolicy
    {
        public const int SupportedApiVersion = 1;
        public const string ApiTypeFullName = "CrucibleUnlock.FourthTrialBossApi";
        public const string WingedMotherPresetKey = "winged_mother";
        public const string WingedMotherPresetAlias = "spider_bat_boss";

        public static bool IsWingedMotherPresetKey(string presetKey)
        {
            if (string.IsNullOrWhiteSpace(presetKey)) return false;
            string trimmed = presetKey.Trim();
            return string.Equals(trimmed, WingedMotherPresetKey, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, WingedMotherPresetAlias, StringComparison.OrdinalIgnoreCase);
        }

        public static SceneAdoptionDecision EvaluateBossesSpawned(
            string presetKey,
            ulong[] memberEntityRaws,
            long[] memberNpcGuids,
            out ulong bossEntityRaw,
            out int memberIndex)
        {
            bossEntityRaw = 0UL;
            memberIndex = -1;

            if (memberEntityRaws != null && memberNpcGuids != null)
            {
                int count = Math.Min(memberEntityRaws.Length, memberNpcGuids.Length);
                for (int i = 0; i < count; ++i)
                {
                    if (memberNpcGuids[i] == WingedMotherCatalog.PrivateBossNpcGuid && memberEntityRaws[i] != 0UL)
                    {
                        bossEntityRaw = memberEntityRaws[i];
                        memberIndex = i;
                        return SceneAdoptionDecision.AdoptPrivateBoss;
                    }
                }
            }

            if (IsWingedMotherPresetKey(presetKey))
                return SceneAdoptionDecision.WarnFallbackVanillaBoss;

            return SceneAdoptionDecision.Ignore;
        }

        public static bool ContainsPrivateBossNpcGuid(long[] memberNpcGuids)
        {
            if (memberNpcGuids == null) return false;
            for (int i = 0; i < memberNpcGuids.Length; ++i)
            {
                if (memberNpcGuids[i] == WingedMotherCatalog.PrivateBossNpcGuid)
                    return true;
            }
            return false;
        }

        public static bool MatchesAdoptedBoss(ulong adoptedBossRaw, ulong[] memberEntityRaws)
        {
            if (adoptedBossRaw == 0UL || memberEntityRaws == null) return false;
            for (int i = 0; i < memberEntityRaws.Length; ++i)
            {
                if (memberEntityRaws[i] == adoptedBossRaw)
                    return true;
            }
            return false;
        }

        public static ExternalSceneTickAction EvaluateExternalSceneTick(
            bool bossExists,
            bool bossAlive,
            bool heroAlive,
            bool inCrucibleRun,
            out string reason)
        {
            if (!inCrucibleRun)
            {
                reason = "scene-crucible-exited";
                return ExternalSceneTickAction.EndedCleanupMinions;
            }

            if (!bossExists)
            {
                reason = "scene-boss-gone";
                return ExternalSceneTickAction.EndedCleanupMinions;
            }

            if (!bossAlive)
            {
                reason = "scene-boss-defeated";
                return ExternalSceneTickAction.BossDefeatedCleanupMinions;
            }

            if (!heroAlive)
            {
                reason = "scene-player-defeated";
                return ExternalSceneTickAction.EndedCleanupMinions;
            }

            reason = "";
            return ExternalSceneTickAction.Continue;
        }

        public static bool ShouldPublishExternalSceneAudio(bool battleEnteredPending, bool bossAlive, bool isDeathAction) =>
            battleEnteredPending && (bossAlive || isDeathAction);

        public static int ComputeExternalSceneParasiteLevel(int bossLevel, int currentParasiteLevel)
        {
            if (bossLevel > 0)
                return Math.Clamp(bossLevel, WingedMotherCatalog.MinEncounterLevel, WingedMotherCatalog.MaxEncounterLevel);
            if (currentParasiteLevel > 0)
                return Math.Clamp(currentParasiteLevel, WingedMotherCatalog.MinEncounterLevel, WingedMotherCatalog.MaxEncounterLevel);
            return WingedMotherCatalog.MinEncounterLevel;
        }
    }

    /// <summary>
    /// Zero-coupling pure-BCL reflection binder for <c>CrucibleUnlock.FourthTrialBossApi</c> v1.
    /// Validates <c>ApiVersion == 1</c> and all event/payload signatures atomically before subscribing;
    /// rolls back cleanly on any mismatch and never propagates exceptions back into the publisher.
    /// </summary>
    public sealed class FourthTrialApiReflectionBinding
    {
        private readonly List<(EventInfo EventInfo, Delegate Handler)> _attached = new(5);
        private PropertyInfo _propFrame;
        private PropertyInfo _propPresetKey;
        private PropertyInfo _propEncounterId;
        private PropertyInfo _propSourcePlaylistGuid;
        private PropertyInfo _propDonorZoneGuid;
        private PropertyInfo _propDonorSpawnerNpcGuid;
        private PropertyInfo _propSpawnerEntityRaw;
        private PropertyInfo _propMemberEntityRaws;
        private PropertyInfo _propMemberNpcGuids;

        private Action<FourthTrialEncounterPayload> _onPrepared;
        private Action<FourthTrialEncounterPayload> _onBossesSpawned;
        private Action<FourthTrialEncounterPayload> _onBattleEnteredPending;
        private Action<FourthTrialEncounterPayload> _onBattleCleared;
        private Action _onEncounterReset;
        private Action<string> _onError;

        public bool IsBound { get; private set; }
        public int BoundApiVersion { get; private set; }

        public bool TryBind(
            Type apiType,
            Action<FourthTrialEncounterPayload> onPrepared,
            Action<FourthTrialEncounterPayload> onBossesSpawned,
            Action<FourthTrialEncounterPayload> onBattleEnteredPending,
            Action<FourthTrialEncounterPayload> onBattleCleared,
            Action onEncounterReset,
            Action<string> onError,
            out string statusReason)
        {
            Detach();
            if (apiType == null)
            {
                statusReason = "api-type-not-found";
                return false;
            }

            try
            {
                if (!TryReadApiVersion(apiType, out int version))
                {
                    statusReason = "api-version-missing-or-invalid";
                    return false;
                }
                if (version != WingedMotherFourthTrialPolicy.SupportedApiVersion)
                {
                    statusReason = "unsupported-api-version=" + version;
                    return false;
                }

                const BindingFlags staticPub = BindingFlags.Public | BindingFlags.Static;
                EventInfo evPrepared = apiType.GetEvent("EncounterPrepared", staticPub);
                EventInfo evSpawned = apiType.GetEvent("BossesSpawned", staticPub);
                EventInfo evPending = apiType.GetEvent("BattleEnteredPending", staticPub);
                EventInfo evCleared = apiType.GetEvent("BattleCleared", staticPub);
                EventInfo evReset = apiType.GetEvent("EncounterReset", staticPub);

                if (evSpawned == null || evPending == null || evCleared == null || evReset == null)
                {
                    statusReason = "required-event-missing";
                    return false;
                }

                Type argsType = ExtractEventArgsType(evSpawned);
                if (argsType == null ||
                    ExtractEventArgsType(evPending) != argsType ||
                    ExtractEventArgsType(evCleared) != argsType ||
                    (evPrepared != null && ExtractEventArgsType(evPrepared) != argsType))
                {
                    statusReason = "event-args-type-mismatch";
                    return false;
                }

                if (!ResolvePayloadProperties(argsType, out statusReason))
                    return false;

                _onPrepared = onPrepared;
                _onBossesSpawned = onBossesSpawned;
                _onBattleEnteredPending = onBattleEnteredPending;
                _onBattleCleared = onBattleCleared;
                _onEncounterReset = onEncounterReset;
                _onError = onError;

                if (evPrepared != null && onPrepared != null && !AttachEvent(evPrepared, nameof(DispatchPrepared)))
                {
                    Detach();
                    statusReason = "attach-failed:EncounterPrepared";
                    return false;
                }
                if (!AttachEvent(evSpawned, nameof(DispatchBossesSpawned)) ||
                    !AttachEvent(evPending, nameof(DispatchBattleEnteredPending)) ||
                    !AttachEvent(evCleared, nameof(DispatchBattleCleared)) ||
                    !AttachEvent(evReset, nameof(DispatchEncounterReset)))
                {
                    Detach();
                    statusReason = "attach-failed";
                    return false;
                }

                BoundApiVersion = version;
                IsBound = true;
                statusReason = "bound-v" + version;
                return true;
            }
            catch (Exception ex)
            {
                Detach();
                statusReason = "bind-exception:" + ex.GetType().Name + ":" + ex.Message;
                return false;
            }
        }

        public void Detach()
        {
            for (int i = _attached.Count - 1; i >= 0; --i)
            {
                try
                {
                    _attached[i].EventInfo.RemoveEventHandler(null, _attached[i].Handler);
                }
                catch (Exception)
                {
                }
            }
            _attached.Clear();
            IsBound = false;
            BoundApiVersion = 0;
            _onPrepared = null;
            _onBossesSpawned = null;
            _onBattleEnteredPending = null;
            _onBattleCleared = null;
            _onEncounterReset = null;
            _onError = null;
        }

        private static bool TryReadApiVersion(Type apiType, out int version)
        {
            version = 0;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            FieldInfo field = apiType.GetField("ApiVersion", flags);
            if (field != null && field.FieldType == typeof(int))
            {
                object raw = field.IsLiteral ? field.GetRawConstantValue() : field.GetValue(null);
                if (raw is int v)
                {
                    version = v;
                    return true;
                }
            }

            PropertyInfo prop = apiType.GetProperty("ApiVersion", flags);
            if (prop != null && prop.PropertyType == typeof(int) && prop.GetMethod != null)
            {
                object raw = prop.GetValue(null);
                if (raw is int v)
                {
                    version = v;
                    return true;
                }
            }

            return false;
        }

        private static Type ExtractEventArgsType(EventInfo ev)
        {
            MethodInfo invoke = ev?.EventHandlerType?.GetMethod("Invoke");
            if (invoke == null) return null;
            ParameterInfo[] pars = invoke.GetParameters();
            if (pars.Length != 2 || pars[0].ParameterType != typeof(object))
                return null;
            return pars[1].ParameterType;
        }

        private bool ResolvePayloadProperties(Type argsType, out string reason)
        {
            const BindingFlags pubInst = BindingFlags.Public | BindingFlags.Instance;
            _propFrame = argsType.GetProperty("Frame", pubInst);
            _propPresetKey = argsType.GetProperty("PresetKey", pubInst);
            _propEncounterId = argsType.GetProperty("EncounterId", pubInst);
            _propSourcePlaylistGuid = argsType.GetProperty("SourcePlaylistGuid", pubInst);
            _propDonorZoneGuid = argsType.GetProperty("DonorZoneGuid", pubInst);
            _propDonorSpawnerNpcGuid = argsType.GetProperty("DonorSpawnerNpcGuid", pubInst);
            _propSpawnerEntityRaw = argsType.GetProperty("SpawnerEntityRaw", pubInst);
            _propMemberEntityRaws = argsType.GetProperty("MemberEntityRaws", pubInst);
            _propMemberNpcGuids = argsType.GetProperty("MemberNpcGuids", pubInst);

            if (_propFrame == null ||
                _propPresetKey == null || _propPresetKey.PropertyType != typeof(string) ||
                _propEncounterId == null || _propEncounterId.PropertyType != typeof(string) ||
                _propMemberEntityRaws == null || _propMemberEntityRaws.PropertyType != typeof(ulong[]) ||
                _propMemberNpcGuids == null || _propMemberNpcGuids.PropertyType != typeof(long[]))
            {
                reason = "event-args-properties-missing";
                return false;
            }

            reason = "ok";
            return true;
        }

        private bool AttachEvent(EventInfo ev, string handlerMethodName)
        {
            if (ev == null || ev.EventHandlerType == null) return false;
            MethodInfo method = typeof(FourthTrialApiReflectionBinding).GetMethod(
                handlerMethodName,
                BindingFlags.NonPublic | BindingFlags.Instance);
            if (method == null) return false;

            Delegate del = Delegate.CreateDelegate(ev.EventHandlerType, this, method, throwOnBindFailure: false);
            if (del == null) return false;
            ev.AddEventHandler(null, del);
            _attached.Add((ev, del));
            return true;
        }

        private void DispatchPrepared(object sender, EventArgs e) =>
            DispatchPayload("EncounterPrepared", e, _onPrepared);

        private void DispatchBossesSpawned(object sender, EventArgs e) =>
            DispatchPayload("BossesSpawned", e, _onBossesSpawned);

        private void DispatchBattleEnteredPending(object sender, EventArgs e) =>
            DispatchPayload("BattleEnteredPending", e, _onBattleEnteredPending);

        private void DispatchBattleCleared(object sender, EventArgs e) =>
            DispatchPayload("BattleCleared", e, _onBattleCleared);

        private void DispatchEncounterReset(object sender, EventArgs e)
        {
            try
            {
                _onEncounterReset?.Invoke();
            }
            catch (Exception ex)
            {
                ReportDispatchError("EncounterReset", ex);
            }
        }

        private void DispatchPayload(string eventName, EventArgs args, Action<FourthTrialEncounterPayload> callback)
        {
            if (callback == null || args == null) return;
            try
            {
                var payload = new FourthTrialEncounterPayload(
                    frameObj: _propFrame?.GetValue(args),
                    presetKey: _propPresetKey?.GetValue(args) as string ?? "",
                    encounterId: _propEncounterId?.GetValue(args) as string ?? "",
                    sourcePlaylistGuid: _propSourcePlaylistGuid?.GetValue(args) is long sp ? sp : 0L,
                    donorZoneGuid: _propDonorZoneGuid?.GetValue(args) is int dz ? dz : 0,
                    donorSpawnerNpcGuid: _propDonorSpawnerNpcGuid?.GetValue(args) is long ds ? ds : 0L,
                    spawnerEntityRaw: _propSpawnerEntityRaw?.GetValue(args) is ulong sr ? sr : 0UL,
                    memberEntityRaws: _propMemberEntityRaws?.GetValue(args) as ulong[] ?? Array.Empty<ulong>(),
                    memberNpcGuids: _propMemberNpcGuids?.GetValue(args) as long[] ?? Array.Empty<long>());
                callback(payload);
            }
            catch (Exception ex)
            {
                ReportDispatchError(eventName, ex);
            }
        }

        private void ReportDispatchError(string eventName, Exception ex)
        {
            try
            {
                _onError?.Invoke(eventName + ": " + ex.GetType().Name + ": " + ex.Message);
            }
            catch (Exception)
            {
            }
        }
    }
}
