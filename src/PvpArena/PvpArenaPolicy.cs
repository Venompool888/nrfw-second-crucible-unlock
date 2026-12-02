using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace PvpArena
{
    internal sealed class DuelHudLogPolicy
    {
        // Four open/close cycles for each of the three presets per diagnostic site.
        internal const int Limit = 4 * 2 * 3;
        private (bool Active, DuelModePreset Preset, int Slots) _last;
        private int _written;

        internal int Observe(bool active, DuelModePreset preset, int slots = 0)
        {
            var state = (active, preset, slots);
            if (_written == Limit || (_written != 0 && _last == state)) return 0;
            _last = state;
            return ++_written;
        }

        internal static string Budget(int n) => n == Limit ? $"; session cap={n}/{Limit}" : "";
    }

    internal sealed class SimFailurePolicy
    {
        public const int Threshold = 30;
        private int _consecutive, _suppressed;
        private long _nextLog;
        private bool _logged;
        public bool Disabled => _consecutive == Threshold;

        public (bool Log, bool Full, int Suppressed) Failure(long nowMs, bool allowDisable = true)
        {
            if (Disabled) return default;
            if (allowDisable) ++_consecutive;
            if (_logged && nowMs < _nextLog && !Disabled)
            {
                ++_suppressed;
                return default;
            }
            var decision = (true, !_logged, _suppressed);
            _logged = true;
            _nextLog = nowMs + 10000;
            _suppressed = 0;
            return decision;
        }

        public void Success() { if (!Disabled) _consecutive = 0; }
        public void Reset()
        {
            _consecutive = _suppressed = 0;
            _nextLog = 0;
            _logged = false;
        }
    }

    internal sealed record FrameOwner(long Epoch, ulong Hero)
    {
        public bool Accepts(FrameOwner issuer) => Epoch > 0 && Hero != 0 && this == issuer;
    }

    // One slot per independent target. Exchanging before executing cannot acknowledge a newer intent.
    internal sealed class IntentSlot<T> where T : class
    {
        internal sealed record Intent(FrameOwner Owner, string Name, T Value);
        private Intent _pending;
        internal void Submit(FrameOwner owner, string name, T value) =>
            System.Threading.Interlocked.Exchange(ref _pending, new Intent(owner, name, value));
        internal Intent Take() => System.Threading.Interlocked.Exchange(ref _pending, null);
    }

    public enum DuelModePreset
    {
        Vanilla = 0,
        OneVOne = 1,
        TwoVTwo = 2
    }

    public enum ArenaVendorTarget
    {
        Armorer = 0,
        Eleanor = 1,
        Both = 2
    }

    public sealed class DuelConfigValues
    {
        public readonly bool DuelsEnabled;
        public readonly bool AutoAcceptDuels;
        public readonly float DuelRadius;
        public readonly float CountdownDuration;
        public readonly float DuelParryCooldown;
        public readonly int StartingFocusValue;
        public readonly DuelModePreset ModePreset;
        public readonly float PvpDamageScalar;

        public DuelConfigValues(
            bool duelsEnabled,
            bool autoAcceptDuels,
            float duelRadius,
            float countdownDuration,
            float duelParryCooldown,
            int startingFocusValue,
            DuelModePreset modePreset,
            float pvpDamageScalar)
        {
            DuelsEnabled = duelsEnabled;
            AutoAcceptDuels = autoAcceptDuels;
            DuelRadius = PvpArenaPolicy.ClampDuelRadius(duelRadius);
            CountdownDuration = PvpArenaPolicy.ClampCountdownDuration(countdownDuration);
            DuelParryCooldown = PvpArenaPolicy.ClampDuelParryCooldown(duelParryCooldown);
            StartingFocusValue = PvpArenaPolicy.ClampStartingFocus(startingFocusValue);
            ModePreset = PvpArenaPolicy.NormalizeDuelMode(modePreset);
            PvpDamageScalar = PvpArenaPolicy.ClampPvpDamageScalar(pvpDamageScalar);
        }

        public static DuelConfigValues VanillaDefaults => new DuelConfigValues(
            duelsEnabled: true,
            autoAcceptDuels: true,
            duelRadius: PvpArenaPolicy.DefaultDuelRadius,
            countdownDuration: PvpArenaPolicy.DefaultCountdownDuration,
            duelParryCooldown: PvpArenaPolicy.DefaultDuelParryCooldown,
            startingFocusValue: PvpArenaPolicy.DefaultStartingFocus,
            modePreset: DuelModePreset.Vanilla,
            pvpDamageScalar: PvpArenaPolicy.DefaultPvpDamageScalar);
    }

    public sealed class ArenaConfigValues
    {
        public readonly bool BypassMatchmakingCheck;
        public readonly bool OnlyRequireOneReadyRematch;
        public readonly float TimeToStartFirstRound;
        public readonly float TimeToStartSubsequentRound;
        public readonly float TimeToStartRestart;
        public readonly float TimeToStartEnd;
        public readonly float TimeToAutoLeave;
        public readonly int RoundWinsNeeded;
        public readonly int MinPlayersRequired;
        public readonly bool TeamDeathmatch;

        public ArenaConfigValues(
            bool bypassMatchmakingCheck,
            bool onlyRequireOneReadyRematch,
            float timeToStartFirstRound,
            float timeToStartSubsequentRound,
            float timeToStartRestart,
            float timeToStartEnd,
            float timeToAutoLeave,
            int roundWinsNeeded,
            int minPlayersRequired,
            bool teamDeathmatch)
        {
            BypassMatchmakingCheck = bypassMatchmakingCheck;
            OnlyRequireOneReadyRematch = onlyRequireOneReadyRematch;
            TimeToStartFirstRound = PvpArenaPolicy.ClampArenaFirstRoundSeconds(timeToStartFirstRound);
            TimeToStartSubsequentRound = PvpArenaPolicy.ClampArenaRoundTransitionSeconds(timeToStartSubsequentRound);
            TimeToStartRestart = PvpArenaPolicy.ClampArenaRoundTransitionSeconds(timeToStartRestart);
            TimeToStartEnd = PvpArenaPolicy.ClampArenaRoundTransitionSeconds(timeToStartEnd);
            TimeToAutoLeave = PvpArenaPolicy.ClampArenaAutoLeaveSeconds(timeToAutoLeave);
            RoundWinsNeeded = PvpArenaPolicy.ClampRoundWinsNeeded(roundWinsNeeded);
            MinPlayersRequired = PvpArenaPolicy.ClampMinPlayers(minPlayersRequired);
            TeamDeathmatch = teamDeathmatch;
        }

        public static ArenaConfigValues Defaults => new ArenaConfigValues(
            bypassMatchmakingCheck: true,
            onlyRequireOneReadyRematch: true,
            timeToStartFirstRound: PvpArenaPolicy.DefaultArenaFirstRoundSeconds,
            timeToStartSubsequentRound: PvpArenaPolicy.DefaultArenaSubsequentRoundSeconds,
            timeToStartRestart: PvpArenaPolicy.DefaultArenaRestartSeconds,
            timeToStartEnd: PvpArenaPolicy.DefaultArenaEndSeconds,
            timeToAutoLeave: PvpArenaPolicy.DefaultArenaAutoLeaveSeconds,
            roundWinsNeeded: PvpArenaPolicy.DefaultRoundWinsNeeded,
            minPlayersRequired: PvpArenaPolicy.DefaultMinPlayers,
            teamDeathmatch: false);
    }

    public readonly struct HookSpec
    {
        public readonly string Type;
        public readonly string Method;
        public readonly string Return;
        public readonly string[] Args;
        public readonly bool IsStatic;

        public HookSpec(string type, string method, string ret, string[] args, bool isStatic = false)
        {
            Type = type;
            Method = method;
            Return = ret;
            Args = args;
            IsStatic = isStatic;
        }
    }

    /// <summary>
    /// Safe bitmask state machine for MoonGameFlags.Pvp (1) and FriendlyFire (4).
    /// Captures the original baseline bits before first mutation and restores ONLY
    /// those managed bits when disabled, leaving all unrelated game flags untouched.
    /// </summary>
    public sealed class GameFlagToggleGuard
    {
        public const int PvpBit = 1;
        public const int FriendlyFireBit = 4;
        public const int ManagedMask = PvpBit | FriendlyFireBit;

        private bool _hasBaseline;
        private int _baselineManagedBits;
        private bool _active;

        public bool HasBaseline => _hasBaseline;
        public bool IsActive => _active;
        public int BaselineManagedBits => _baselineManagedBits;

        public int Apply(int currentFlags, bool ffaEnabled, bool enablePvpFlag, bool enableFriendlyFireFlag)
        {
            if (!ffaEnabled)
                return Restore(currentFlags);

            if (!_hasBaseline)
            {
                _baselineManagedBits = currentFlags & ManagedMask;
                _hasBaseline = true;
            }

            int desiredManaged = 0;
            if (enablePvpFlag) desiredManaged |= PvpBit;
            if (enableFriendlyFireFlag) desiredManaged |= FriendlyFireBit;

            _active = true;
            return (currentFlags & ~ManagedMask) | desiredManaged;
        }

        public int Restore(int currentFlags)
        {
            if (!_hasBaseline)
            {
                _active = false;
                return currentFlags;
            }

            int restored = (currentFlags & ~ManagedMask) | (_baselineManagedBits & ManagedMask);
            _hasBaseline = false;
            _baselineManagedBits = 0;
            _active = false;
            return restored;
        }

        public void Reset()
        {
            _hasBaseline = false;
            _baselineManagedBits = 0;
            _active = false;
        }
    }

    /// <summary>
    /// Edge-triggered chord detector for Ctrl+F10 that rejects bare F10, Alt/Shift modifiers,
    /// unfocused windows, and held-key repeats so it never conflicts with F6/F7/F8/F9/F10.
    /// </summary>
    public sealed class HotkeyChordDetector
    {
        private bool _prevTriggerHeld;

        public bool Update(bool appFocused, bool ctrlDown, bool altDown, bool shiftDown, bool f10Down)
        {
            if (!appFocused)
            {
                _prevTriggerHeld = f10Down;
                return false;
            }

            bool chordActive = ctrlDown && !altDown && !shiftDown && f10Down;
            bool fired = chordActive && !_prevTriggerHeld;
            // Keep latched while F10 remains physically held so releasing Ctrl early cannot cause a double-fire.
            _prevTriggerHeld = f10Down && (_prevTriggerHeld || chordActive);
            return fired;
        }

        public void Reset() => _prevTriggerHeld = false;
    }

    /// <summary>
    /// Pure managed policy, GUID registry, clamping rules, and PE metadata contract for NRFWPvpArena.
    /// Zero Unity, IL2CPP, Harmony, or MelonLoader dependencies so unit tests and PE audits compile directly.
    /// </summary>
    public static class PvpArenaPolicy
    {
        public const string Version = "0.1.0-combo.20261203-1";
        public const string AssemblyName = "NRFWPvpArena";
        public const string PreferencesCategory = "NRFWPvpArena";

        // Public Steam build 22928553 read-only guard constants (no local file hashing).
        public const string ExpectedSteamBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedGlobalMetadataSize = 31206504L;

        // Verified public 22928553 Quantum Asset GUIDs.
        public const long DuelArenaDirectorStrategyGuid = 4581900943963594870L;
        public const long SacramentGallowsFfaZoneStrategyGuid = 3089636192571771173L;
        public const long FfaPvpTeamGuid = 4133615016788940150L;

        // Arena Master Armor Set (ArmorSetData -> Body + Pants pieces; Helm=0, Gloves=0 in public QDB).
        public const long HeroArenaMasterArmorSetGuid = 1214747862514311865L;
        public const long ArenaMasterBodyArmorGuid = 1590565894226228649L;
        public const long ArenaMasterPantsArmorGuid = 161134237623219289L;
        public const int FallbackArmorBaseItemValue = 120;

        // Arena Master NPC assets.
        public const long NpcArenaMasterSacramentGuid = 7328464800814641L;
        public const long NpcArenaMasterArenaGuid = 1513479757279137265L;
        public const long ArenaMasterEntityDataGuid = 1647631821062208665L;

        // Dynamic strategy GUID reserved for local test MatchmakingPVPDirector (checked against DynamicAssetDB before registration).
        public const long LocalTestMatchmakingStrategyGuid = 4915200530000001001L;

        // Shipped unconditional ConditionCollection template source (Ilaria L1 stock table).
        public const long UnconditionalStockTemplateTableGuid = 924711130397017698L;

        // Sacrament Armorer (Mira & Meri) independent root RewardVendorTableData stock tables (L1, L4, L5, L6).
        // L2 (2921205890940851996) and L3 (2001550883718706408) inherit L1 via AdditionalTables and must NOT be written directly.
        public static readonly long[] SacramentArmorerStockTableGuids =
        {
            146417259757245415L,
            1058393572879376532L,
            3234531522379520587L,
            218541156741075969L
        };

        // Sacrament Enchantress (Eleanor) root RewardVendorTableData stock table (L1 ONLY).
        // L2 (3738671504455853270) and L3 (1832707910838892569) inherit L1 via AdditionalTables, and TownEconomy
        // chains L4/L5/L6 (1333443564544948874, 114373307671387212, 3395828812775541147) to L3->L2->L1.
        // Injecting ONLY into Eleanor L1 prevents duplicate Arena Master armor rows across L2..L6.
        public static readonly long[] EleanorStockTableGuids =
        {
            2158456436930729744L
        };

        // Inherited L2/L3 and TownEconomy-chained Eleanor L4/L5/L6 tables kept as explicit regression guard
        // (must stay excluded from injection targets).
        public static readonly long[] InheritedL2L3StockTableGuids =
        {
            2921205890940851996L,
            2001550883718706408L,
            3738671504455853270L,
            1832707910838892569L,
            1333443564544948874L,
            114373307671387212L,
            3395828812775541147L
        };

        public static readonly long[] ArenaMasterArmorPieceGuids =
        {
            ArenaMasterBodyArmorGuid,
            ArenaMasterPantsArmorGuid
        };

        // Module A defaults & bounds.
        public const float MinDuelRadius = 5f;
        public const float MaxDuelRadius = 60f;
        public const float DefaultDuelRadius = 15f;

        public const float MinCountdownDuration = 1f;
        public const float MaxCountdownDuration = 30f;
        public const float DefaultCountdownDuration = 7.3f;

        public const float MinDuelParryCooldown = 0f;
        public const float MaxDuelParryCooldown = 10f;
        public const float DefaultDuelParryCooldown = 1.0f;

        public const int MinStartingFocus = 0;
        public const int MaxStartingFocus = 100;
        public const int DefaultStartingFocus = 50;

        public const float MinPvpDamageScalar = 0.1f;
        public const float MaxPvpDamageScalar = 3.0f;
        public const float DefaultPvpDamageScalar = 1.0f;

        // Module C Arena defaults & bounds.
        public const float MinArenaFirstRoundSeconds = 1f;
        public const float MaxArenaFirstRoundSeconds = 30f;
        public const float DefaultArenaFirstRoundSeconds = 10f;

        public const float MinArenaTransitionSeconds = 0.5f;
        public const float MaxArenaTransitionSeconds = 20f;
        public const float DefaultArenaSubsequentRoundSeconds = 4f;
        public const float DefaultArenaRestartSeconds = 6f;
        public const float DefaultArenaEndSeconds = 5f;

        public const float MinArenaAutoLeaveSeconds = 2f;
        public const float MaxArenaAutoLeaveSeconds = 60f;
        public const float DefaultArenaAutoLeaveSeconds = 7f;

        public const int MinRoundWinsNeeded = 1;
        public const int MaxRoundWinsNeeded = 5;
        public const int DefaultRoundWinsNeeded = 2;

        public const int MinArenaPlayers = 1;
        public const int MaxArenaPlayers = 4;
        public const int DefaultMinPlayers = 1;

        public const float DefaultNpcSummonDistance = 2.5f;
        public const float MinNpcSummonDistance = 1.0f;
        public const float MaxNpcSummonDistance = 8.0f;

        // Virtual key codes for Ctrl+F10 (avoiding F6/F7/F8/F9/bare F10).
        public const int VkControl = 0x11;
        public const int VkShift = 0x10;
        public const int VkMenuAlt = 0x12;
        public const int VkF10 = 0x79;

        public static bool IsValidPositiveGuid(long guid) => guid > 0;

        public static bool AreAllDistinctPositiveGuids(IEnumerable<long> guids)
        {
            if (guids == null) return false;
            var seen = new HashSet<long>();
            int count = 0;
            foreach (long g in guids)
            {
                if (!IsValidPositiveGuid(g) || !seen.Add(g))
                    return false;
                count++;
            }
            return count > 0;
        }

        public static float ClampFinite(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                return fallback;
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

        public static float ClampDuelRadius(float v) => ClampFinite(v, MinDuelRadius, MaxDuelRadius, DefaultDuelRadius);
        public static float ClampCountdownDuration(float v) => ClampFinite(v, MinCountdownDuration, MaxCountdownDuration, DefaultCountdownDuration);
        public static float ClampDuelParryCooldown(float v) => ClampFinite(v, MinDuelParryCooldown, MaxDuelParryCooldown, DefaultDuelParryCooldown);
        public static int ClampStartingFocus(int v) => ClampInt(v, MinStartingFocus, MaxStartingFocus);
        public static float ClampPvpDamageScalar(float v) => ClampFinite(v, MinPvpDamageScalar, MaxPvpDamageScalar, DefaultPvpDamageScalar);

        public static float ClampArenaFirstRoundSeconds(float v) => ClampFinite(v, MinArenaFirstRoundSeconds, MaxArenaFirstRoundSeconds, DefaultArenaFirstRoundSeconds);
        public static float ClampArenaRoundTransitionSeconds(float v) => ClampFinite(v, MinArenaTransitionSeconds, MaxArenaTransitionSeconds, DefaultArenaSubsequentRoundSeconds);
        public static float ClampArenaAutoLeaveSeconds(float v) => ClampFinite(v, MinArenaAutoLeaveSeconds, MaxArenaAutoLeaveSeconds, DefaultArenaAutoLeaveSeconds);
        public static int ClampRoundWinsNeeded(int v) => ClampInt(v, MinRoundWinsNeeded, MaxRoundWinsNeeded);
        public static int ClampMinPlayers(int v) => ClampInt(v, MinArenaPlayers, MaxArenaPlayers);
        public static float ClampNpcSummonDistance(float v) => ClampFinite(v, MinNpcSummonDistance, MaxNpcSummonDistance, DefaultNpcSummonDistance);

        public static DuelModePreset NormalizeDuelMode(DuelModePreset preset) =>
            Enum.IsDefined(typeof(DuelModePreset), preset) ? preset : DuelModePreset.Vanilla;

        public static DuelModePreset ParseDuelMode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DuelModePreset.Vanilla;
            string s = raw.Trim();
            if (s.Equals("1v1", StringComparison.OrdinalIgnoreCase) || s.Equals("OneVOne", StringComparison.OrdinalIgnoreCase))
                return DuelModePreset.OneVOne;
            if (s.Equals("2v2", StringComparison.OrdinalIgnoreCase) || s.Equals("TwoVTwo", StringComparison.OrdinalIgnoreCase))
                return DuelModePreset.TwoVTwo;
            return DuelModePreset.Vanilla;
        }

        public static ArenaVendorTarget ParseVendorTarget(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return ArenaVendorTarget.Both;
            string s = raw.Trim();
            if (s.Equals("Armorer", StringComparison.OrdinalIgnoreCase) || s.Equals("MiraAndMeri", StringComparison.OrdinalIgnoreCase))
                return ArenaVendorTarget.Armorer;
            if (s.Equals("Eleanor", StringComparison.OrdinalIgnoreCase))
                return ArenaVendorTarget.Eleanor;
            if (s.Equals("Both", StringComparison.OrdinalIgnoreCase))
                return ArenaVendorTarget.Both;
            return ArenaVendorTarget.Armorer;
        }

        public static long[] ResolveVendorStockTables(ArenaVendorTarget target)
        {
            switch (target)
            {
                case ArenaVendorTarget.Armorer:
                    return (long[])SacramentArmorerStockTableGuids.Clone();
                case ArenaVendorTarget.Eleanor:
                    return (long[])EleanorStockTableGuids.Clone();
                case ArenaVendorTarget.Both:
                    var combined = new long[SacramentArmorerStockTableGuids.Length + EleanorStockTableGuids.Length];
                    Array.Copy(SacramentArmorerStockTableGuids, 0, combined, 0, SacramentArmorerStockTableGuids.Length);
                    Array.Copy(EleanorStockTableGuids, 0, combined, SacramentArmorerStockTableGuids.Length, EleanorStockTableGuids.Length);
                    return combined;
                default:
                    return (long[])SacramentArmorerStockTableGuids.Clone();
            }
        }

        public static bool IsExpectedManifestBuild(string appManifestContent, out string detectedBuild)
        {
            detectedBuild = "";
            if (string.IsNullOrEmpty(appManifestContent))
                return false;
            Match match = Regex.Match(appManifestContent, "\"buildid\"\\s+\"([0-9]+)\"");
            if (!match.Success)
                return false;
            detectedBuild = match.Groups[1].Value;
            return detectedBuild == ExpectedSteamBuildId;
        }

        public static bool ShouldBlockFfaZone(bool ffaEnabled, bool allowGallowsZone, long strategyGuid)
        {
            if (strategyGuid != SacramentGallowsFfaZoneStrategyGuid)
                return false;
            return !ffaEnabled || !allowGallowsZone;
        }

        /// <summary>
        /// Every Harmony hook installed by NRFWPvpArena. Verified 1-to-1 by tools/PvpArenaHookAudit.
        /// Note: DuelBalanceRuntimeAPI.GetEffectiveDuelParryCooldown (RVA 0x09DD2D0) is intentionally NOT hooked
        /// because MSVC /OPT:ICF folds it with 81 unrelated methods (including UnityConverterInitializer).
        /// Parry cooldown is written directly onto DuelArenaDirectorStrategyData.DuelParryCooldown instead.
        /// </summary>
        public static readonly HookSpec[] Hooks =
        {
            new HookSpec("Il2CppQuantum.MoonQuantumGame", "OnDestroy", "System.Void", Array.Empty<string>()),
            new HookSpec(
                "Il2CppQuantum.SystemSetup", "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" }, isStatic: true),
            new HookSpec(
                "Il2CppQuantum.EndOfFrameSystem", "Update", "System.Void",
                new[] { "Il2CppQuantum.Frame" }),
            new HookSpec(
                "Il2CppQuantum.CommandProcessingSystem", "ExecuteDuelPlayerCommand", "System.Void",
                new[] { "Il2CppQuantum.Frame", "System.Int32", "Il2CppQuantum.DuelPlayerCommand" }),
            new HookSpec(
                "Il2CppQuantum.DuelArenaDirector", "StartDuelMatch", "System.Void",
                new[] { "Il2CppQuantum.Frame", "System.Int32" }),
            new HookSpec(
                "Il2CppQuantum.DuelArenaDirector", "EndDuelWithWinner", "System.Void",
                new[] { "Il2CppQuantum.Frame", "System.Int32", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef", "Il2CppQuantum.DuelEndReason", "System.Boolean" }),
            new HookSpec(
                "Il2CppQuantum.DuelBalanceRuntimeAPI", "TryGetPvpDamageScalarOverride", "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "Il2CppPhoton.Deterministic.FP&" }, isStatic: true),
            new HookSpec(
                "Il2CppMoon.Forsaken.DuelUIHUD", "SetVisible", "System.Void",
                new[] { "System.Boolean" }),
            new HookSpec(
                "Il2CppMoon.Forsaken.DuelUIHUD", "SetTwoVTwoUiActive", "System.Void",
                new[] { "System.Boolean" }),
            new HookSpec(
                "Il2CppQuantum.FreeForAllPVPDirector", "OnCharacterEngaged", "System.Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.RuntimeCharacterReference" }),
            new HookSpec(
                "Il2CppQuantum.FreeForAllPVPDirector", "OnCharacterDisengaged", "System.Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.RuntimeCharacterReference" }),
            new HookSpec(
                "Il2CppQuantum.VendorInventoryRestockDirector", "TryRestockVendor", "System.Void",
                new[] { "Il2CppQuantum.Frame" }),
            new HookSpec(
                "Il2CppQuantum.MatchmakingPVPDirector", "UpdateNoActiveMatch", "System.Void",
                new[] { "Il2CppQuantum.Frame" }),
            new HookSpec(
                "Il2CppMoon.Forsaken.MatchmakingArenaResultsScreen", "OnEnterState", "System.Void",
                Array.Empty<string>())
        };
    }
}
