using System;

namespace CrucibleUnlock
{
    public enum BossRoomWakeMode
    {
        WakeAllOnPending = 0,
        CoordinatorManaged = 1
    }

    public enum BossRoomHudMode
    {
        Native = 0,
        SuppressToNoBoss = 1,
        KeepersDynamicMultiBar = 2,
        CustomSingleBar = 3,
        CustomMultiBar = 4
    }

    public sealed class BossRoomMemberPlacement
    {
        public string ProfileKey { get; set; }
        public long NpcGuid { get; set; }
        public long FallbackNpcGuid { get; set; }
        public string DisplayName { get; set; }
        public string DisplayNameZh { get; set; }
        public string DisplayNameEn { get; set; }
        public bool UseCustomPosition { get; set; }
        public long XRaw { get; set; }
        public long YRaw { get; set; }
        public long ZRaw { get; set; }
        public long FacingRaw { get; set; }
        public double HealthMultiplier { get; set; } = 1.0;
        public double DamageMultiplier { get; set; } = 1.0;
        public double PoiseDamageBonus { get; set; }
        public double PoiseDefenseBonus { get; set; }
        public double BuildupThresholdMultiplier { get; set; } = 1.0;

        public bool HasStatOverrides =>
            Math.Abs(HealthMultiplier - 1.0) > 1e-6 ||
            Math.Abs(DamageMultiplier - 1.0) > 1e-6 ||
            Math.Abs(BuildupThresholdMultiplier - 1.0) > 1e-6 ||
            Math.Abs(PoiseDamageBonus) > 1e-6 ||
            Math.Abs(PoiseDefenseBonus) > 1e-6;
    }

    public sealed class BossRoomEncounterSpec
    {
        public string Id { get; set; }
        public string PresetKey { get; set; }
        public long SourcePlaylistGuid { get; set; }
        public long DonorSpawnerNpcGuid { get; set; }
        public int DonorZoneGuid { get; set; }
        public BossRoomWakeMode WakeMode { get; set; }
        public BossRoomHudMode HudMode { get; set; }
        public bool ForceIsBoss { get; set; }
        public bool DeferBossTracesUntilAllDead { get; set; } = true;
        public BossRoomMemberPlacement[] Members { get; set; }
    }

    // Pure decisions and verified native invariants for replacing any Crucible boss room
    // encounter (donor BossEnemySpawnerOverride / NpcSpawnerData -> 1..4 restored/custom NPCs).
    // No game types; tested offline in RuntimePolicyTests.
    public static class BossRoomEncounterPolicy
    {
        // Native BossBattleDirector.get_MainBossCountMax() == 4 (public 22928553).
        // GetMainBosses, UpdateAiCoordinator and RescaleBosses stackalloc 4 slots and throw
        // ArgumentOutOfRangeException if MainNpc + MinionsList exceeds 4.
        public const int MainBossCountMax = 4;

        // Native BossEnemySpawnerOverride.OnUpdateEntityInstance (05A04AEB) writes State = 5
        // and Spawned = 1 when spawning; BehaviourType == 1 requires rising edge (!WasTriggered && Triggered).
        public const int BossSpawnerNativeSpawnedState = 5;
        public const int BossSpawnerTriggeredBehaviourType = 1;

        public const int BossBattleStateInactive = 1;
        public const int BossBattleStatePending = 2;
        public const int BossBattleStateResetting = 3;
        public const int BossBattleStateDefeated = 4;

        // SpawningAPI.SnapPositionToGround (05B47E80) casts downward 2.0m starting AT desired.Y with
        // ZERO upward lift, missing sloped floors above desired.Y. Two overlapping probes give a continuous
        // [-1.90m, +1.90m] ground-capture band around any nominal room center Y.
        public const long GroundSnapHighLiftRaw = 124518L; // +1.90m (16.16 FP)
        public const long GroundSnapLowLiftRaw = 6554L;    // +0.10m (16.16 FP)

        public static int SelectGroundSnapStage(long highProbeYRaw, long highSnappedYRaw, long lowProbeYRaw, long lowSnappedYRaw)
        {
            if (highSnappedYRaw < highProbeYRaw) return 1;
            if (lowSnappedYRaw < lowProbeYRaw) return 2;
            return 0;
        }

        public static bool ValidateSpec(BossRoomEncounterSpec spec, out string error)
        {
            if (spec == null) { error = "spec is null"; return false; }
            if (string.IsNullOrWhiteSpace(spec.Id)) { error = "spec Id is empty"; return false; }
            if (spec.SourcePlaylistGuid == 0) { error = spec.Id + ": SourcePlaylistGuid is 0"; return false; }
            if (spec.DonorSpawnerNpcGuid == 0) { error = spec.Id + ": DonorSpawnerNpcGuid is 0"; return false; }
            if (spec.DonorZoneGuid == 0) { error = spec.Id + ": DonorZoneGuid is 0"; return false; }
            if (spec.Members == null || spec.Members.Length < 1 || spec.Members.Length > MainBossCountMax)
            {
                int count = spec.Members?.Length ?? 0;
                error = $"{spec.Id}: member count {count} must be in [1, {MainBossCountMax}]";
                return false;
            }
            for (int i = 0; i < spec.Members.Length; ++i)
            {
                var member = spec.Members[i];
                if (member == null || (string.IsNullOrWhiteSpace(member.ProfileKey) && member.NpcGuid == 0))
                {
                    error = $"{spec.Id}: member[{i}] requires ProfileKey or non-zero NpcGuid";
                    return false;
                }
            }
            error = null;
            return true;
        }

        public static long ScaleCustomStatRaw(BossRoomMemberPlacement member, int statType, long raw)
        {
            if (member == null) return raw;
            const double fpScale = 65536.0;
            switch (statType)
            {
                case 0: // StatType.MaxHealth
                    return ScaleMultiplier(raw, member.HealthMultiplier);
                case 11: // StatType.Damage
                    return ScaleMultiplier(raw, member.DamageMultiplier);
                case 50: // StatType.BuildupThresholdCoefficient
                    return ScaleMultiplier(raw, member.BuildupThresholdMultiplier);
                case 12: // StatType.PoiseDamage
                    return AddBonusRaw(raw, member.PoiseDamageBonus, fpScale);
                case 55: // StatType.PoiseDefense
                    return AddBonusRaw(raw, member.PoiseDefenseBonus, fpScale);
                default:
                    return raw;
            }
        }

        private static long ScaleMultiplier(long raw, double multiplier)
        {
            if (raw <= 0 || !double.IsFinite(multiplier) || Math.Abs(multiplier - 1.0) <= 1e-6) return raw;
            double clamped = multiplier < 0.05 ? 0.05 : (multiplier > 100.0 ? 100.0 : multiplier);
            double scaled = raw * clamped;
            if (!double.IsFinite(scaled) || scaled >= long.MaxValue) return long.MaxValue;
            if (scaled <= 1.0) return 1L;
            return (long)Math.Round(scaled);
        }

        private static long AddBonusRaw(long raw, double bonus, double fpScale)
        {
            if (!double.IsFinite(bonus) || Math.Abs(bonus) <= 1e-6) return raw;
            double clamped = bonus < -1000.0 ? -1000.0 : (bonus > 1000.0 ? 1000.0 : bonus);
            double delta = Math.Round(clamped * fpScale);
            double result = raw + delta;
            if (!double.IsFinite(result)) return raw;
            if (result >= long.MaxValue) return long.MaxValue;
            if (result <= long.MinValue) return long.MinValue;
            return (long)result;
        }

        public static string ResolveMemberDisplayName(BossRoomMemberPlacement member, string currentLabel, string uiCultureName)
        {
            if (member == null) return currentLabel;
            if (!string.IsNullOrWhiteSpace(member.DisplayName)) return member.DisplayName.Trim();
            bool preferZh = IsChineseLocale(currentLabel, uiCultureName);
            if (preferZh && !string.IsNullOrWhiteSpace(member.DisplayNameZh)) return member.DisplayNameZh.Trim();
            if (!preferZh && !string.IsNullOrWhiteSpace(member.DisplayNameEn)) return member.DisplayNameEn.Trim();
            if (!string.IsNullOrWhiteSpace(member.DisplayNameEn)) return member.DisplayNameEn.Trim();
            if (!string.IsNullOrWhiteSpace(member.DisplayNameZh)) return member.DisplayNameZh.Trim();
            return currentLabel;
        }

        private static bool IsChineseLocale(string label, string uiCultureName)
        {
            if (!string.IsNullOrEmpty(label))
            {
                for (int i = 0; i < label.Length; ++i)
                {
                    char ch = label[i];
                    if (ch >= '\u4E00' && ch <= '\u9FFF') return true;
                }
            }
            return !string.IsNullOrEmpty(uiCultureName) &&
                   uiCultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        }

        public static bool HasPlaylistSpec(BossRoomEncounterSpec[] specs, long sourcePlaylist)
        {
            if (specs == null || sourcePlaylist == 0) return false;
            for (int i = 0; i < specs.Length; ++i)
                if (specs[i] != null && specs[i].SourcePlaylistGuid == sourcePlaylist) return true;
            return false;
        }

        public static BossRoomEncounterSpec FindSpec(BossRoomEncounterSpec[] specs, long sourcePlaylist, long spawnerNpcGuid)
        {
            if (specs == null || sourcePlaylist == 0 || spawnerNpcGuid == 0) return null;
            for (int i = 0; i < specs.Length; ++i)
            {
                var spec = specs[i];
                if (spec != null && spec.SourcePlaylistGuid == sourcePlaylist && spec.DonorSpawnerNpcGuid == spawnerNpcGuid)
                    return spec;
            }
            return null;
        }

        public static BossRoomEncounterSpec FindSpecByZone(BossRoomEncounterSpec[] specs, long sourcePlaylist, int zoneGuid)
        {
            if (specs == null || sourcePlaylist == 0 || zoneGuid == 0) return null;
            for (int i = 0; i < specs.Length; ++i)
            {
                var spec = specs[i];
                if (spec != null && spec.SourcePlaylistGuid == sourcePlaylist && spec.DonorZoneGuid == zoneGuid)
                    return spec;
            }
            return null;
        }

        // Mirrors BossEnemySpawnerOverride.OnUpdateEntityInstance (05A04820..05A04AD0):
        // only replace when Spawned <= 0, conditions pass, and (non-triggered OR rising edge).
        public static bool ShouldSpawnOnBossOverrideTick(
            bool routeActive,
            long sourcePlaylist,
            long spawnerNpcGuid,
            bool alreadySpawned,
            int behaviourType,
            bool triggered,
            bool wasTriggered,
            bool conditionsPassed,
            BossRoomEncounterSpec spec)
        {
            if (!routeActive || alreadySpawned || !conditionsPassed || spec == null) return false;
            if (sourcePlaylist != spec.SourcePlaylistGuid || spawnerNpcGuid != spec.DonorSpawnerNpcGuid) return false;
            if (behaviourType == BossSpawnerTriggeredBehaviourType && (wasTriggered || !triggered)) return false;
            return true;
        }

        // Fallback path for any boss room whose spawner uses base NpcSpawnerData instead of BossEnemySpawnerOverride.
        public static bool ShouldReplaceStaticTrySpawn(
            bool routeActive,
            long sourcePlaylist,
            long spawnerNpcGuid,
            bool alreadySpawned,
            BossRoomEncounterSpec spec) =>
            routeActive && !alreadySpawned && spec != null &&
            sourcePlaylist == spec.SourcePlaylistGuid && spawnerNpcGuid == spec.DonorSpawnerNpcGuid;

        // Native BossBattleDirector.SetAvailableForFightStateOnAllEnemies (059FE780) only toggles MainNpc,
        // leaving any extra bosses in MinionsList frozen/invincible unless woken here.
        public static bool ShouldWakeMinionsOnPending(bool routeActive, long sourcePlaylist, int zoneGuid, BossRoomEncounterSpec spec) =>
            routeActive && spec != null &&
            sourcePlaylist == spec.SourcePlaylistGuid &&
            zoneGuid == spec.DonorZoneGuid &&
            spec.WakeMode == BossRoomWakeMode.WakeAllOnPending &&
            spec.Members != null && spec.Members.Length > 1;

        public static bool ShouldFormCouncilOnPending(bool battleFound, int battleState) =>
            battleFound && battleState == BossBattleStatePending;

        // Loudly flag if the player enters a donor boss room (Pending) while our replacement hook never fired.
        public static bool ShouldReportUnreplacedBossOnPending(
            bool routeActive,
            long sourcePlaylist,
            int zoneGuid,
            int battleState,
            bool hasReplacementSpawner,
            BossRoomEncounterSpec spec) =>
            routeActive && spec != null &&
            sourcePlaylist == spec.SourcePlaylistGuid &&
            zoneGuid == spec.DonorZoneGuid &&
            battleState == BossBattleStatePending &&
            !hasReplacementSpawner;

        public static bool ShouldSuppressBossHud(bool routeActive, long sourcePlaylist, int zoneGuid, BossRoomEncounterSpec spec) =>
            routeActive && spec != null &&
            sourcePlaylist == spec.SourcePlaylistGuid &&
            zoneGuid == spec.DonorZoneGuid &&
            spec.HudMode == BossRoomHudMode.SuppressToNoBoss;

        // Native BossBattleDirector.AllAssociatedEnemiesHaveDied (059FEBC0) ignores alive MinionsList
        // members unless they carry MinionComponent.IsMainBossProxy, while Crucible UpdateCheckFloorClear
        // (05C99D54) skips any entity carrying MinionComponent. Keep the boss battle alive until every
        // present replacement member in MainNpc + MinionsList has died.
        public static bool ShouldKeepBossBattleAlive(
            bool routeActive,
            long sourcePlaylist,
            int zoneGuid,
            bool nativeAllDead,
            int livingPresentMembers,
            BossRoomEncounterSpec spec) =>
            routeActive && nativeAllDead && livingPresentMembers > 0 && spec != null &&
            sourcePlaylist == spec.SourcePlaylistGuid &&
            zoneGuid == spec.DonorZoneGuid;
    }
}
