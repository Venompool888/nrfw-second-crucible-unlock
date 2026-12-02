using System;
using System.Globalization;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        // Module A: Free Duel enhancement & 1v1 / 2v2 balance / HUD diagnostics.
        private static volatile bool _duelOverrideEnabled = true;
        private static volatile bool _duelDirty = true;
        private static volatile bool _duelResetRequested;
        private static volatile bool _duelHudDiagnostics = true;

        private static DuelConfigValues _duelConfig = DuelConfigValues.VanillaDefaults;
        private static bool _duelVanillaCaptured;
        private static DuelConfigValues _duelVanillaSnapshot = DuelConfigValues.VanillaDefaults;

        private static int _duelActiveCount;
        private static bool _duelHudLastVisible;
        private static bool _duelHudLastTwoVTwo;
        private static string _duelLastEvent = "none";

        internal static bool DuelOverrideEnabled
        {
            get => _duelOverrideEnabled;
            set { _duelOverrideEnabled = value; _duelDirty = true; }
        }

        internal static DuelConfigValues DuelConfig => _duelConfig;
        internal static int DuelActiveCount => _duelActiveCount;
        internal static bool DuelHudLastVisible => _duelHudLastVisible;
        internal static bool DuelHudLastTwoVTwo => _duelHudLastTwoVTwo;
        internal static string DuelLastEvent => _duelLastEvent;

        internal static void SyncDuelConfigFromPrefs()
        {
            _duelOverrideEnabled = PrefDuelOverrideEnabled?.Value ?? true;
            _duelHudDiagnostics = PrefDuelHudDiagnostics?.Value ?? true;
            _duelConfig = new DuelConfigValues(
                duelsEnabled: PrefDuelsEnabled?.Value ?? true,
                autoAcceptDuels: PrefAutoAcceptDuels?.Value ?? true,
                duelRadius: PrefDuelRadius?.Value ?? PvpArenaPolicy.DefaultDuelRadius,
                countdownDuration: PrefCountdownDuration?.Value ?? PvpArenaPolicy.DefaultCountdownDuration,
                duelParryCooldown: PrefDuelParryCooldown?.Value ?? PvpArenaPolicy.DefaultDuelParryCooldown,
                startingFocusValue: PrefStartingFocusValue?.Value ?? PvpArenaPolicy.DefaultStartingFocus,
                modePreset: PvpArenaPolicy.ParseDuelMode(PrefDuelModePreset?.Value),
                pvpDamageScalar: PrefPvpDamageScalar?.Value ?? PvpArenaPolicy.DefaultPvpDamageScalar);
            _duelDirty = true;
        }

        internal static void UpdateDuelConfig(DuelConfigValues next)
        {
            _duelConfig = next;
            if (PrefDuelsEnabled != null) PrefDuelsEnabled.Value = next.DuelsEnabled;
            if (PrefAutoAcceptDuels != null) PrefAutoAcceptDuels.Value = next.AutoAcceptDuels;
            if (PrefDuelRadius != null) PrefDuelRadius.Value = next.DuelRadius;
            if (PrefCountdownDuration != null) PrefCountdownDuration.Value = next.CountdownDuration;
            if (PrefDuelParryCooldown != null) PrefDuelParryCooldown.Value = next.DuelParryCooldown;
            if (PrefStartingFocusValue != null) PrefStartingFocusValue.Value = next.StartingFocusValue;
            if (PrefDuelModePreset != null) PrefDuelModePreset.Value = next.ModePreset == DuelModePreset.OneVOne ? "1v1" : next.ModePreset == DuelModePreset.TwoVTwo ? "2v2" : "Vanilla";
            if (PrefPvpDamageScalar != null) PrefPvpDamageScalar.Value = next.PvpDamageScalar;
            if (PrefDuelOverrideEnabled != null) PrefDuelOverrideEnabled.Value = _duelOverrideEnabled;
            _duelDirty = true;
        }

        internal static void RequestDuelResetToVanilla()
        {
            _duelResetRequested = true;
        }

        private static void ResetDuelStateOnReload()
        {
            _duelVanillaCaptured = false;
            _duelDirty = true;
            _duelResetRequested = false;
            _duelActiveCount = 0;
            _duelHudLastVisible = false;
            _duelHudLastTwoVTwo = false;
            _duelLastEvent = "none";
        }

        private static void TickDuelModule(Frame f)
        {
            if ((_verifiedFrames % 30) == 0)
            {
                try { _duelActiveCount = DuelAPI.GetActiveDuelCount(f); }
                catch (Exception ex) { HookFailed(nameof(DuelAPI.GetActiveDuelCount), ex); }
            }

            if (!_duelDirty && !_duelResetRequested)
                return;

            bool reset = _duelResetRequested, waiting = false;
            DuelArenaDirectorStrategyData strategy;
            try
            {
                strategy = FindAsset<DuelArenaDirectorStrategyData>(f, PvpArenaPolicy.DuelArenaDirectorStrategyGuid);
                if (strategy == null) { waiting = true; return; }
            }
            finally
            {
                if (!waiting) { _duelDirty = false; _duelResetRequested = false; }
            }

            if (!_duelVanillaCaptured)
            {
                _duelVanillaSnapshot = new DuelConfigValues(
                    duelsEnabled: strategy.DuelsEnabled,
                    autoAcceptDuels: strategy.AutoAcceptDuels,
                    duelRadius: FpToFloat(strategy.DuelRadius),
                    countdownDuration: FpToFloat(strategy.CountdownDuration),
                    duelParryCooldown: FpToFloat(strategy.DuelParryCooldown),
                    startingFocusValue: strategy.StartingFocusValue,
                    modePreset: DuelModePreset.Vanilla,
                    pvpDamageScalar: PvpArenaPolicy.DefaultPvpDamageScalar);
                _duelVanillaCaptured = true;
                Write("[duel] captured vanilla duelArenaDirectorStrategy: enabled=" + _duelVanillaSnapshot.DuelsEnabled +
                      "; autoAccept=" + _duelVanillaSnapshot.AutoAcceptDuels +
                      "; radius=" + _duelVanillaSnapshot.DuelRadius.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; countdown=" + _duelVanillaSnapshot.CountdownDuration.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; parryCd=" + _duelVanillaSnapshot.DuelParryCooldown.ToString("0.##", CultureInfo.InvariantCulture) +
                      "; focus=" + _duelVanillaSnapshot.StartingFocusValue);
            }

            if (reset)
            {
                UpdateDuelConfig(_duelVanillaSnapshot);
                _duelDirty = false;
                ApplyDuelStrategy(strategy, _duelVanillaSnapshot, "reset-vanilla");
                return;
            }

            var target = _duelOverrideEnabled ? _duelConfig : _duelVanillaSnapshot;
            ApplyDuelStrategy(strategy, target, _duelOverrideEnabled ? "override" : "vanilla");
        }

        private static void ApplyDuelStrategy(DuelArenaDirectorStrategyData strategy, DuelConfigValues cfg, string reason)
        {
            strategy.DuelsEnabled = cfg.DuelsEnabled;
            strategy.AutoAcceptDuels = cfg.AutoAcceptDuels;
            strategy.DuelRadius = SecondsToFp(cfg.DuelRadius);
            strategy.CountdownDuration = SecondsToFp(cfg.CountdownDuration);
            strategy.DuelParryCooldown = SecondsToFp(cfg.DuelParryCooldown);
            strategy.StartingFocusValue = cfg.StartingFocusValue;

            Write("[duel] applied(" + reason + ") guid=" + PvpArenaPolicy.DuelArenaDirectorStrategyGuid +
                  "; enabled=" + cfg.DuelsEnabled +
                  "; autoAccept=" + cfg.AutoAcceptDuels +
                  "; radius=" + cfg.DuelRadius.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; countdown=" + cfg.CountdownDuration.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; parryCd=" + cfg.DuelParryCooldown.ToString("0.##", CultureInfo.InvariantCulture) +
                  "; focus=" + cfg.StartingFocusValue +
                  "; preset=" + cfg.ModePreset +
                  "; dmgScalar=" + cfg.PvpDamageScalar.ToString("0.##", CultureInfo.InvariantCulture));
        }

        // ---- Module A Harmony callbacks ----

        private static void AfterExecuteDuelCommand(Frame __0, int __1, DuelPlayerCommand __2)
        {
            try
            {
                if (!_enabled || DuelTick.Disabled || !_duelHudDiagnostics || __0 == null || !__0.IsVerified) return;
                _duelLastEvent = "Cmd:" + __2.CommandType + " p=" + __1 + " target=" + __2.TargetPlayer.Raw;
                Write("[duel-cmd] playerIndex=" + __1 + "; type=" + __2.CommandType + "; target=" + __2.TargetPlayer.Raw +
                      "; duelsEnabled=" + DuelAPI.AreDuelsEnabled(__0) + "; active=" + DuelAPI.GetActiveDuelCount(__0));
            }
            catch (Exception ex) { HookFailed(nameof(AfterExecuteDuelCommand), ex); }
        }

        private static void AfterStartDuelMatch(DuelArenaDirector __instance, Frame __0, int __1)
        {
            try
            {
                if (!_enabled || DuelTick.Disabled || !_duelHudDiagnostics || __0 == null || !__0.IsVerified) return;
                int active = __instance != null ? __instance.GetActiveDuelCount(__0) : 0;
                _duelActiveCount = active;
                _duelLastEvent = "Start idx=" + __1 + " active=" + active;
                Write("[duel] StartDuelMatch duelIndex=" + __1 + "; activeDuels=" + active + "; preset=" + _duelConfig.ModePreset);
            }
            catch (Exception ex) { HookFailed(nameof(AfterStartDuelMatch), ex); }
        }

        private static void AfterEndDuelWithWinner(DuelArenaDirector __instance, Frame __0, int __1, EntityRef __2, EntityRef __3, DuelEndReason __4, bool __5)
        {
            try
            {
                if (!_enabled || DuelTick.Disabled || !_duelHudDiagnostics || __0 == null || !__0.IsVerified) return;
                _duelLastEvent = "End idx=" + __1 + " reason=" + __4;
                Write("[duel] EndDuelWithWinner duelIndex=" + __1 + "; winner=" + __2.Raw + "; loser=" + __3.Raw +
                      "; reason=" + __4 + "; restoreLoserHp=" + __5);
            }
            catch (Exception ex) { HookFailed(nameof(AfterEndDuelWithWinner), ex); }
        }

        private static void AfterTryGetPvpDamageScalarOverride(Frame __0, ref FP __1, ref bool __result)
        {
            try
            {
                if (!_enabled || DuelTick.Disabled || !_duelOverrideEnabled || _duelConfig.ModePreset == DuelModePreset.Vanilla) return;
                __1 = SecondsToFp(_duelConfig.PvpDamageScalar);
                __result = true;
            }
            catch (Exception ex) { HookFailed(nameof(AfterTryGetPvpDamageScalarOverride), ex); }
        }

        private static void AfterDuelHudSetVisible(DuelUIHUD __instance, bool __0)
        {
            if (!_enabled) return;
            _duelHudLastVisible = __0;
            if (!_duelHudDiagnostics) return;
            int slots = __instance != null ? __instance.OpponentPortraitSlotCount : 0;
            Write("[duel-hud] SetVisible=" + __0 + "; opponentSlots=" + slots + "; preset=" + _duelConfig.ModePreset);
            if (__0 && __instance != null && _duelOverrideEnabled && _duelConfig.ModePreset != DuelModePreset.Vanilla)
            {
                bool wantTwoVTwo = _duelConfig.ModePreset == DuelModePreset.TwoVTwo;
                if (_duelHudLastTwoVTwo != wantTwoVTwo)
                {
                    try { __instance.SetTwoVTwoUiActive(wantTwoVTwo); }
                    catch (Exception ex) { Write("[duel-hud] preset layout sync error: " + ex.Message); }
                }
            }
        }

        private static void BeforeDuelHudSetTwoVTwo(ref bool __0)
        {
            if (!_enabled || !_duelOverrideEnabled) return;
            if (_duelConfig.ModePreset == DuelModePreset.OneVOne)
                __0 = false;
            else if (_duelConfig.ModePreset == DuelModePreset.TwoVTwo)
                __0 = true;
        }

        private static void AfterDuelHudSetTwoVTwo(bool __0)
        {
            if (!_enabled) return;
            _duelHudLastTwoVTwo = __0;
            if (_duelHudDiagnostics)
                Write("[duel-hud] SetTwoVTwoUiActive=" + __0 + "; preset=" + _duelConfig.ModePreset);
        }
    }
}
