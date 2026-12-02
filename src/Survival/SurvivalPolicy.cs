using System;
using System.Collections.Generic;
using System.Globalization;

namespace Survival
{
    public readonly struct QuestStateThresholdBaseline
    {
        public readonly long QuestAssetId;
        public readonly int MinAverageLevel;

        public QuestStateThresholdBaseline(long questAssetId, int minAverageLevel)
        {
            QuestAssetId = questAssetId;
            MinAverageLevel = minAverageLevel;
        }
    }

    // Official 264-byte SurvivalModeConfig baseline extracted from public build 22928553
    // (resources.assets PathID 3364). Pure managed constants shared by runtime and unit tests.
    public static class SurvivalBaseline
    {
        public const int OfficialAssetBytes = 264;
        public const long OfficialAssetPathId = 3364L;

        public const bool ForceSurvivalModeInEditor = false;
        public const bool DisableTutorialMode = false;
        public const bool ActivateHungerSystem = true;
        public const float HungerDecayRate = 0.5f;
        public const float MaxHungerCapacity = 300.0f;
        public const float StarvationThreshold = 10.0f;
        public const float StarvationDamageRate = 5.0f;
        public const float CombatHungerMultiplier = 0.0f;
        public const float MovementHungerMultiplier = 0.0f;
        public const float RestingHungerMultiplier = 0.5f;
        public const float RespawnHungerRefillFraction = 0.25f;
        public const bool ActivateTimeOfDayImmediately = true;
        public const float StartTimeOfDay = 5.0f;
        public const bool EnablePermadeath = false;
        public const bool EnableLimitedRespawn = true;
        public const int MaxRespawnAttempts = 3;
        public const bool DropInventoryOnDeath = true;
        public const bool OneChanceDeathBag = true;
        public const bool DisableWhispers = false;
        public const bool DisablePreplacedBonfires = true;
        public const bool AutoOpenStoryTimelines = false;
        public const float SurvivalPlacementPrecision = 0.5f;
        public const bool ProgressAdjustDanger = true;
        public const int ProgressUpdateSeconds = 10;
        public const int ProgressFullRampMinutes = 120;
        public const int ProgressMaxDangerBump = 3;
        public const bool FactionProgressionEnabled = true;
        public const int FactionRotationMinutes = 5;
        public const bool FactionRotateOnlyWhenFogged = true;
        public const bool DisableSafeHavensInSurvival = true;
        public const bool EnableQuestStateProgression = true;
        public const bool DebugMode = true;
        public const bool LogSurvivalEvents = true;
        public const bool QuantumDebugLogs = false;

        public static readonly QuestStateThresholdBaseline[] QuestStateThresholds =
        {
            new QuestStateThresholdBaseline(2344511009826408226L, 6),
            new QuestStateThresholdBaseline(4388173644832162255L, 15),
            new QuestStateThresholdBaseline(2147998074007696596L, 15),
            new QuestStateThresholdBaseline(3228468299284194153L, 24),
            new QuestStateThresholdBaseline(2830529973870807155L, 24),
            new QuestStateThresholdBaseline(3723036162959996460L, 26),
        };
    }

    public sealed record SurvivalSettings
    {
        // Safety iron law: MUST default to false so installing NRFWSurvival.dll
        // never silently converts a player's main save into hardcore survival mode.
        public bool Enabled { get; init; }
        public string SurvivalRealmName { get; init; } = string.Empty;

        public bool EnableHunger { get; init; } = SurvivalBaseline.ActivateHungerSystem;
        public bool EnableStarvationDamage { get; init; } = true;
        public float MaxHunger { get; init; } = SurvivalBaseline.MaxHungerCapacity;
        public float HungerDecayPerSecond { get; init; } = SurvivalBaseline.HungerDecayRate;
        public float StarvationThreshold { get; init; } = SurvivalBaseline.StarvationThreshold;
        public float StarvationDamagePerSecond { get; init; } = SurvivalBaseline.StarvationDamageRate;
        public float CombatHungerMultiplier { get; init; } = SurvivalBaseline.CombatHungerMultiplier;
        public float MovementHungerMultiplier { get; init; } = SurvivalBaseline.MovementHungerMultiplier;
        public float RestingHungerMultiplier { get; init; } = SurvivalBaseline.RestingHungerMultiplier;
        public float RespawnHungerRefillFraction { get; init; } = SurvivalBaseline.RespawnHungerRefillFraction;

        public bool ActivateTimeOfDayImmediately { get; init; } = SurvivalBaseline.ActivateTimeOfDayImmediately;
        public float StartTimeOfDay { get; init; } = SurvivalBaseline.StartTimeOfDay;
        public bool EnablePermadeath { get; init; } = SurvivalBaseline.EnablePermadeath;
        public bool EnableLimitedRespawn { get; init; } = SurvivalBaseline.EnableLimitedRespawn;
        public int MaxRespawnAttempts { get; init; } = SurvivalBaseline.MaxRespawnAttempts;
        public bool DropInventoryOnDeath { get; init; } = SurvivalBaseline.DropInventoryOnDeath;
        public bool OneChanceDeathBag { get; init; } = SurvivalBaseline.OneChanceDeathBag;
        public bool DisableWhispers { get; init; } = SurvivalBaseline.DisableWhispers;
        public bool DisablePreplacedBonfires { get; init; } = SurvivalBaseline.DisablePreplacedBonfires;
        public bool AutoOpenStoryTimelines { get; init; } = SurvivalBaseline.AutoOpenStoryTimelines;
        public float PlacementPrecision { get; init; } = SurvivalBaseline.SurvivalPlacementPrecision;
        public bool EnableDangerProgression { get; init; } = SurvivalBaseline.ProgressAdjustDanger;
        public int DangerUpdateSeconds { get; init; } = SurvivalBaseline.ProgressUpdateSeconds;
        public int DangerFullRampMinutes { get; init; } = SurvivalBaseline.ProgressFullRampMinutes;
        public int DangerMaxBump { get; init; } = SurvivalBaseline.ProgressMaxDangerBump;
        public bool EnableFactionProgression { get; init; } = SurvivalBaseline.FactionProgressionEnabled;
        public int FactionRotationMinutes { get; init; } = SurvivalBaseline.FactionRotationMinutes;
        public bool FactionRotateOnlyWhenFogged { get; init; } = SurvivalBaseline.FactionRotateOnlyWhenFogged;
        public bool DisableSafeHavens { get; init; } = SurvivalBaseline.DisableSafeHavensInSurvival;
        public bool EnableQuestProgression { get; init; } = SurvivalBaseline.EnableQuestStateProgression;
        public bool QuantumDebugLogs { get; init; } = SurvivalBaseline.QuantumDebugLogs;
        public bool ShowHud { get; init; } = true;
        public int HudToggleVk { get; init; } = SurvivalPolicy.DefaultHudToggleVk;

        public float EffectiveHungerDecayPerSecond => EnableHunger ? HungerDecayPerSecond : 0f;
        public float EffectiveStarvationDamagePerSecond => (EnableHunger && EnableStarvationDamage) ? StarvationDamagePerSecond : 0f;

        public SurvivalSettings CloneSanitized()
        {
            float maxHunger = SurvivalPolicy.ClampFloat(MaxHunger, 10f, 10000f, SurvivalBaseline.MaxHungerCapacity);
            return new SurvivalSettings
            {
                Enabled = Enabled,
                SurvivalRealmName = (SurvivalRealmName ?? string.Empty).Trim(),
                EnableHunger = EnableHunger,
                EnableStarvationDamage = EnableStarvationDamage,
                MaxHunger = maxHunger,
                HungerDecayPerSecond = SurvivalPolicy.ClampFloat(HungerDecayPerSecond, 0f, 100f, SurvivalBaseline.HungerDecayRate),
                StarvationThreshold = SurvivalPolicy.ClampFloat(StarvationThreshold, 0f, maxHunger, Math.Min(SurvivalBaseline.StarvationThreshold, maxHunger)),
                StarvationDamagePerSecond = SurvivalPolicy.ClampFloat(StarvationDamagePerSecond, 0f, 500f, SurvivalBaseline.StarvationDamageRate),
                CombatHungerMultiplier = SurvivalPolicy.ClampFloat(CombatHungerMultiplier, 0f, 10f, SurvivalBaseline.CombatHungerMultiplier),
                MovementHungerMultiplier = SurvivalPolicy.ClampFloat(MovementHungerMultiplier, 0f, 10f, SurvivalBaseline.MovementHungerMultiplier),
                RestingHungerMultiplier = SurvivalPolicy.ClampFloat(RestingHungerMultiplier, 0f, 10f, SurvivalBaseline.RestingHungerMultiplier),
                RespawnHungerRefillFraction = SurvivalPolicy.ClampFloat(RespawnHungerRefillFraction, 0f, 1f, SurvivalBaseline.RespawnHungerRefillFraction),
                ActivateTimeOfDayImmediately = ActivateTimeOfDayImmediately,
                StartTimeOfDay = SurvivalPolicy.ClampFloat(StartTimeOfDay, 0f, 24f, SurvivalBaseline.StartTimeOfDay),
                EnablePermadeath = EnablePermadeath,
                EnableLimitedRespawn = EnableLimitedRespawn,
                MaxRespawnAttempts = SurvivalPolicy.ClampInt(MaxRespawnAttempts, 0, 99),
                DropInventoryOnDeath = DropInventoryOnDeath,
                OneChanceDeathBag = OneChanceDeathBag,
                DisableWhispers = DisableWhispers,
                DisablePreplacedBonfires = DisablePreplacedBonfires,
                AutoOpenStoryTimelines = AutoOpenStoryTimelines,
                PlacementPrecision = SurvivalPolicy.ClampFloat(PlacementPrecision, 0.05f, 5f, SurvivalBaseline.SurvivalPlacementPrecision),
                EnableDangerProgression = EnableDangerProgression,
                DangerUpdateSeconds = SurvivalPolicy.ClampInt(DangerUpdateSeconds, 1, 3600),
                DangerFullRampMinutes = SurvivalPolicy.ClampInt(DangerFullRampMinutes, 1, 1440),
                DangerMaxBump = SurvivalPolicy.ClampInt(DangerMaxBump, 0, 20),
                EnableFactionProgression = EnableFactionProgression,
                FactionRotationMinutes = SurvivalPolicy.ClampInt(FactionRotationMinutes, 1, 1440),
                FactionRotateOnlyWhenFogged = FactionRotateOnlyWhenFogged,
                DisableSafeHavens = DisableSafeHavens,
                EnableQuestProgression = EnableQuestProgression,
                QuantumDebugLogs = QuantumDebugLogs,
                ShowHud = ShowHud,
                HudToggleVk = SurvivalPolicy.SanitizeVirtualKey(HudToggleVk, SurvivalPolicy.DefaultHudToggleVk),
            };
        }
    }

    public readonly struct SurvivalHudSnapshot
    {
        public readonly bool SessionActive;
        public readonly bool HasBoundHero;
        public readonly bool HungerEnabled;
        public readonly bool HasHungerComponent;
        public readonly bool HungerInitialized;
        public readonly float CurrentHunger;
        public readonly float MaxHunger;
        public readonly float StarvationThreshold;
        public readonly bool PermadeathEnabled;
        public readonly bool LimitedRespawnEnabled;
        public readonly int MaxRespawnAttempts;
        public readonly int DeathsUsed;
        public readonly bool HasDangerInfo;
        public readonly int CurrentDangerLevel;
        public readonly int BaseDangerLevel;
        public readonly int MaxDangerLevel;
        public readonly string RegionName;
        public readonly string RealmName;

        public SurvivalHudSnapshot(
            bool sessionActive,
            bool hasBoundHero,
            bool hungerEnabled,
            bool hasHungerComponent,
            bool hungerInitialized,
            float currentHunger,
            float maxHunger,
            float starvationThreshold,
            bool permadeathEnabled,
            bool limitedRespawnEnabled,
            int maxRespawnAttempts,
            int deathsUsed,
            bool hasDangerInfo,
            int currentDangerLevel,
            int baseDangerLevel,
            int maxDangerLevel,
            string regionName,
            string realmName)
        {
            SessionActive = sessionActive;
            HasBoundHero = hasBoundHero;
            HungerEnabled = hungerEnabled;
            HasHungerComponent = hasHungerComponent;
            HungerInitialized = hungerInitialized;
            CurrentHunger = currentHunger;
            MaxHunger = maxHunger;
            StarvationThreshold = starvationThreshold;
            PermadeathEnabled = permadeathEnabled;
            LimitedRespawnEnabled = limitedRespawnEnabled;
            MaxRespawnAttempts = maxRespawnAttempts;
            DeathsUsed = deathsUsed;
            HasDangerInfo = hasDangerInfo;
            CurrentDangerLevel = currentDangerLevel;
            BaseDangerLevel = baseDangerLevel;
            MaxDangerLevel = maxDangerLevel;
            RegionName = regionName ?? string.Empty;
            RealmName = realmName ?? string.Empty;
        }
    }

    public sealed class HotkeyEdgeState
    {
        private bool _wasDown;

        public bool Step(bool isWindowFocused, bool isKeyDown)
        {
            if (!isWindowFocused)
            {
                _wasDown = false;
                return false;
            }
            bool triggered = isKeyDown && !_wasDown;
            _wasDown = isKeyDown;
            return triggered;
        }

        private bool _armed;
        public bool StepBare(bool eligible, bool down)
        {
            if (!eligible) _armed = false;
            else if (!down) _armed = true;
            return Step(eligible && _armed, down);
        }
        public void Reset() { _wasDown = _armed = false; }
    }

    internal sealed class SurvivalFaultBudget
    {
        private int _consecutive, _suppressed;
        private bool _reported;
        private long _next;
        public bool Disabled { get; private set; }
        public void Success() => _consecutive = 0;
        public string Failure(string site, Exception e, long now, int limit)
        {
            if (Disabled) return null;
            Disabled = ++_consecutive >= limit;
            string line = null;
            if (!_reported) { _reported = true; _next = now + 10000; line = $"ERROR [{site}] {e}"; }
            else if (++_suppressed > 0 && (Disabled || now >= _next))
            { line = $"ERROR [{site}] suppressed={_suppressed}"; _suppressed = 0; _next = now + 10000; }
            return Disabled ? line + $" DISABLED [{site}] consecutive={_consecutive}" : line;
        }
    }

    public static class SurvivalPolicy
    {
        public const string Version = "0.1.0-combo.20261203-1";
        public static bool SavePreferences(Action applyAndSave, Action restore, Action<Exception> report)
        {
            try { applyAndSave(); return true; }
            catch (Exception e) { report(e); restore(); return false; }
        }
        public static bool ShouldShowHud(bool active, bool visible, bool bound) => active && visible && bound;
        public static bool MatchesRequest(long issued, long current, long hero, long bound) => issued == current && hero != 0 && hero == bound;
        public const string PublicBuildId = "22928553";
        public const int DefaultHudToggleVk = 0x75; // VK_F6

        public const string SurvivalProgressionSystemName = "SurvivalProgressionSystem";
        public const string SurvivalQuestProgressionSystemName = "SurvivalQuestProgressionSystem";

        public static readonly string[] RequiredMissingSystems =
        {
            SurvivalProgressionSystemName,
            SurvivalQuestProgressionSystemName,
        };

        public static readonly string[] AlreadyRegisteredSystems =
        {
            "SurvivalHungerSystem",
            "SurvivalFoodConsumptionSystem",
            "SurvivalSpawnFilterSystem",
        };

        public static SurvivalSettings CreateSafeDefaultSettings() => new SurvivalSettings().CloneSanitized();

        public static float ClampFloat(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        public static int SanitizeVirtualKey(int vk, int fallback) =>
            (vk >= 0x08 && vk <= 0xFE) ? vk : fallback;

        public static bool ShouldActivateSession(SurvivalSettings settings, bool? isOffline, string realmName, out string reason)
        {
            if (settings == null || !settings.Enabled)
            {
                reason = "disabled_by_config";
                return false;
            }
            if (isOffline != true)
            {
                reason = "online_or_unknown_session_blocked";
                return false;
            }
            string filter = (settings.SurvivalRealmName ?? string.Empty).Trim();
            if (filter.Length > 0)
            {
                string actual = (realmName ?? string.Empty).Trim();
                if (!string.Equals(actual, filter, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "realm_name_mismatch";
                    return false;
                }
            }
            reason = "activated";
            return true;
        }

        public static string[] FindMissingSystems(IEnumerable<string> presentSystemNames)
        {
            var present = new HashSet<string>(StringComparer.Ordinal);
            if (presentSystemNames != null)
            {
                foreach (string name in presentSystemNames)
                {
                    if (!string.IsNullOrEmpty(name)) present.Add(name);
                }
            }
            var missing = new List<string>(RequiredMissingSystems.Length);
            for (int i = 0; i < RequiredMissingSystems.Length; ++i)
            {
                string required = RequiredMissingSystems[i];
                if (!present.Contains(required)) missing.Add(required);
            }
            return missing.ToArray();
        }

        public static float ComputeHungerFraction(float current, float max)
        {
            if (float.IsNaN(current) || float.IsInfinity(current) || float.IsNaN(max) || float.IsInfinity(max) || max <= 0f)
                return 0f;
            float ratio = current / max;
            if (ratio < 0f) return 0f;
            if (ratio > 1f) return 1f;
            return ratio;
        }

        public static bool IsStarving(SurvivalHudSnapshot snapshot)
        {
            if (!snapshot.HungerEnabled || !snapshot.HasHungerComponent || !snapshot.HungerInitialized)
                return false;
            if (float.IsNaN(snapshot.CurrentHunger) || float.IsInfinity(snapshot.CurrentHunger))
                return false;
            return snapshot.CurrentHunger <= snapshot.StarvationThreshold;
        }

        public static int RemainingRespawns(int maxRespawnAttempts, int deathsUsed)
        {
            int max = Math.Max(0, maxRespawnAttempts);
            int used = Math.Max(0, deathsUsed);
            return Math.Max(0, max - used);
        }

        public static string FormatHungerLine(SurvivalHudSnapshot snapshot)
        {
            if (!snapshot.HungerEnabled)
                return "Hunger: OFF";
            if (!snapshot.HasHungerComponent || !snapshot.HungerInitialized || float.IsNaN(snapshot.MaxHunger) || snapshot.MaxHunger <= 0f)
                return "Hunger: Syncing...";
            float current = ClampFloat(snapshot.CurrentHunger, 0f, snapshot.MaxHunger, 0f);
            float max = snapshot.MaxHunger;
            int pct = (int)Math.Round(ComputeHungerFraction(current, max) * 100f);
            string baseText = string.Format(
                CultureInfo.InvariantCulture,
                "Hunger: {0:0}/{1:0} ({2}%)",
                current,
                max,
                pct);
            return IsStarving(snapshot) ? baseText + " [STARVING]" : baseText;
        }

        public static string FormatRespawnLine(SurvivalHudSnapshot snapshot)
        {
            if (snapshot.PermadeathEnabled)
                return "Respawns: PERMADEATH";
            if (!snapshot.LimitedRespawnEnabled)
                return "Respawns: Unlimited";
            int max = Math.Max(0, snapshot.MaxRespawnAttempts);
            int rem = RemainingRespawns(max, snapshot.DeathsUsed);
            string text = string.Format(CultureInfo.InvariantCulture, "Respawns: {0}/{1}", rem, max);
            return rem == 0 ? text + " [LIMIT]" : text;
        }

        public static string FormatDangerLine(SurvivalHudSnapshot snapshot)
        {
            if (!snapshot.HasDangerInfo)
                return "Danger: --";
            string text = string.Format(
                CultureInfo.InvariantCulture,
                "Danger: Lv {0} (Base {1}, Max {2})",
                snapshot.CurrentDangerLevel,
                snapshot.BaseDangerLevel,
                snapshot.MaxDangerLevel);
            string region = (snapshot.RegionName ?? string.Empty).Trim();
            if (region.Length > 0)
            {
                if (region.Length > 24) region = region.Substring(0, 24);
                text += " · " + region;
            }
            return text;
        }

        public static string FormatHeaderLine(SurvivalHudSnapshot snapshot)
        {
            string realm = (snapshot.RealmName ?? string.Empty).Trim();
            if (realm.Length > 20) realm = realm.Substring(0, 20);
            return realm.Length > 0
                ? "SURVIVAL · " + realm + "  [F6]"
                : "SURVIVAL MODE  [F6]";
        }
    }
}
