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
        private static volatile DuelConfigValues _duelUi = DuelConfigValues.VanillaDefaults;
        private static Action _restoreDuel;
        private static volatile bool _duelHudDiagnostics = true;

        private static volatile DuelConfigValues _duelConfig = DuelConfigValues.VanillaDefaults;
        private static bool _duelVanillaCaptured;
        private static volatile DuelConfigValues _duelVanillaSnapshot = DuelConfigValues.VanillaDefaults;

        private static int _duelActiveCount;
        private static volatile DuelHudLogPolicy _visibleLog = new(), _twoVTwoLog = new();
        private static bool _duelHudLastVisible;
        private static bool _duelHudLastTwoVTwo;
        private static string _duelLastEvent = "none";

        internal static bool DuelOverrideEnabled
        {
            get => PrefDuelOverrideEnabled.Value;
            set { PrefDuelOverrideEnabled.Value = value; UpdateDuelConfig(_duelUi); }
        }

        internal static DuelConfigValues DuelConfig => _duelUi;
        internal static int DuelActiveCount => _duelActiveCount;
        internal static bool DuelHudLastVisible => _duelHudLastVisible;
        internal static bool DuelHudLastTwoVTwo => _duelHudLastTwoVTwo;
        internal static string DuelLastEvent => _duelLastEvent;

        internal static void SyncDuelConfigFromPrefs()
        {
            _duelOverrideEnabled = PrefDuelOverrideEnabled?.Value ?? true;
            _duelHudDiagnostics = PrefDuelHudDiagnostics?.Value ?? true;
            _duelUi = _duelConfig = new DuelConfigValues(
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
            _duelUi = next;
            bool enabled = DuelOverrideEnabled;
            Submit(Slot.Duel, "duel-config", _ => { _duelConfig = next; _duelOverrideEnabled = enabled; _duelDirty = true; });
            if (PrefDuelsEnabled != null) PrefDuelsEnabled.Value = next.DuelsEnabled;
            if (PrefAutoAcceptDuels != null) PrefAutoAcceptDuels.Value = next.AutoAcceptDuels;
            if (PrefDuelRadius != null) PrefDuelRadius.Value = next.DuelRadius;
            if (PrefCountdownDuration != null) PrefCountdownDuration.Value = next.CountdownDuration;
            if (PrefDuelParryCooldown != null) PrefDuelParryCooldown.Value = next.DuelParryCooldown;
            if (PrefStartingFocusValue != null) PrefStartingFocusValue.Value = next.StartingFocusValue;
            if (PrefDuelModePreset != null) PrefDuelModePreset.Value = next.ModePreset == DuelModePreset.OneVOne ? "1v1" : next.ModePreset == DuelModePreset.TwoVTwo ? "2v2" : "Vanilla";
            if (PrefPvpDamageScalar != null) PrefPvpDamageScalar.Value = next.PvpDamageScalar;

        }

        internal static void RequestDuelResetToVanilla()
        {
            // Reset disables the override: exact FP values, not the clamped slider representation, are restored.
            PrefDuelOverrideEnabled.Value = false;
            UpdateDuelConfig(_duelVanillaSnapshot);
        }

        private static void ResetDuelStateOnReload()
        {
            _duelVanillaCaptured = false;
            _duelDirty = true;
            _duelVanillaSnapshot = DuelConfigValues.VanillaDefaults;
            _duelActiveCount = 0;
            _visibleLog = new();
            _twoVTwoLog = new();
            _duelHudLastVisible = false;
            _duelHudLastTwoVTwo = false;
            _duelLastEvent = "none";
        }

        private static void TickDuelModule(Frame f)
        {
            if ((_verifiedFrames % 30) == 0 && !SiteDisabled(nameof(DuelAPI.GetActiveDuelCount)))
            {
                try { _duelActiveCount = DuelAPI.GetActiveDuelCount(f); SiteSuccess(nameof(DuelAPI.GetActiveDuelCount)); }
                catch (Exception ex) { HookFailed(nameof(DuelAPI.GetActiveDuelCount), ex); }
            }

            if (!_duelDirty)
                return;

            if (!_duelOverrideEnabled) { Release(ref _restoreDuel); _duelDirty = false; _duelVanillaCaptured = false; return; }
            bool waiting = false;
            DuelArenaDirectorStrategyData strategy;
            try
            {
                strategy = FindAsset<DuelArenaDirectorStrategyData>(f, PvpArenaPolicy.DuelArenaDirectorStrategyGuid);
                if (strategy == null) { waiting = true; return; }
            }
            finally
            {
                if (!waiting) _duelDirty = false;
            }

            if (!_duelVanillaCaptured)
            {
                var enabled = strategy.DuelsEnabled; var accept = strategy.AutoAcceptDuels;
                var radius = strategy.DuelRadius; var countdown = strategy.CountdownDuration;
                var cooldown = strategy.DuelParryCooldown; var focus = strategy.StartingFocusValue;
                _restoreDuel = () => { strategy.DuelsEnabled = enabled; strategy.AutoAcceptDuels = accept;
                    strategy.DuelRadius = radius; strategy.CountdownDuration = countdown;
                    strategy.DuelParryCooldown = cooldown; strategy.StartingFocusValue = focus; };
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

            ApplyDuelStrategy(strategy, _duelConfig, "override");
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
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || DuelTick.Disabled || !_duelHudDiagnostics || SiteDisabled(nameof(AfterExecuteDuelCommand)) || __0 == null || !__0.IsVerified) return;
                _duelLastEvent = "Cmd:" + __2.CommandType + " p=" + __1 + " target=" + __2.TargetPlayer.Raw;
                Write("[duel-cmd] playerIndex=" + __1 + "; type=" + __2.CommandType + "; target=" + __2.TargetPlayer.Raw +
                      "; duelsEnabled=" + DuelAPI.AreDuelsEnabled(__0) + "; active=" + DuelAPI.GetActiveDuelCount(__0));
                SiteSuccess(nameof(AfterExecuteDuelCommand));
            }
            catch (Exception ex) { HookFailed(nameof(AfterExecuteDuelCommand), ex); }
        }

        private static void AfterStartDuelMatch(DuelArenaDirector __instance, Frame __0, int __1)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || DuelTick.Disabled || !_duelHudDiagnostics || SiteDisabled(nameof(AfterStartDuelMatch)) || __0 == null || !__0.IsVerified) return;
                int active = __instance != null ? __instance.GetActiveDuelCount(__0) : 0;
                _duelActiveCount = active;
                _duelLastEvent = "Start idx=" + __1 + " active=" + active;
                Write("[duel] StartDuelMatch duelIndex=" + __1 + "; activeDuels=" + active + "; preset=" + _duelConfig.ModePreset);
                SiteSuccess(nameof(AfterStartDuelMatch));
            }
            catch (Exception ex) { HookFailed(nameof(AfterStartDuelMatch), ex); }
        }

        private static void AfterEndDuelWithWinner(DuelArenaDirector __instance, Frame __0, int __1, EntityRef __2, EntityRef __3, DuelEndReason __4, bool __5)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || DuelTick.Disabled || !_duelHudDiagnostics || SiteDisabled(nameof(AfterEndDuelWithWinner)) || __0 == null || !__0.IsVerified) return;
                _duelLastEvent = "End idx=" + __1 + " reason=" + __4;
                Write("[duel] EndDuelWithWinner duelIndex=" + __1 + "; winner=" + __2.Raw + "; loser=" + __3.Raw +
                      "; reason=" + __4 + "; restoreLoserHp=" + __5);
                SiteSuccess(nameof(AfterEndDuelWithWinner));
            }
            catch (Exception ex) { HookFailed(nameof(AfterEndDuelWithWinner), ex); }
        }

        private static void AfterTryGetPvpDamageScalarOverride(Frame __0, ref FP __1, ref bool __result)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || DuelTick.Disabled || SiteDisabled(nameof(AfterTryGetPvpDamageScalarOverride))) return;
                if (_duelOverrideEnabled && _duelConfig.ModePreset != DuelModePreset.Vanilla && Writable(__0))
                {
                    __1 = SecondsToFp(_duelConfig.PvpDamageScalar);
                    __result = true;
                }
                SiteSuccess(nameof(AfterTryGetPvpDamageScalarOverride));
            }
            catch (Exception ex) { HookFailed(nameof(AfterTryGetPvpDamageScalarOverride), ex); }
        }

        private static void AfterDuelHudSetVisible(DuelUIHUD __instance, bool __0)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || SiteDisabled(nameof(AfterDuelHudSetVisible))) return;
                _duelHudLastVisible = __0;
                if (!_duelHudDiagnostics) return;
                var config = _duelConfig;
                int slots = __instance != null ? __instance.OpponentPortraitSlotCount : 0;
                int n = _visibleLog.Observe(__0, config.ModePreset, slots);
                if (n != 0)
                    Write($"[duel-hud] SetVisible={__0}; opponentSlots={slots}; preset={config.ModePreset}{DuelHudLogPolicy.Budget(n)}");
                if (__0 && __instance != null && _duelOverrideEnabled && config.ModePreset != DuelModePreset.Vanilla)
                {
                    bool wantTwoVTwo = config.ModePreset == DuelModePreset.TwoVTwo;
                    if (_duelHudLastTwoVTwo != wantTwoVTwo) __instance.SetTwoVTwoUiActive(wantTwoVTwo);
                }
                SiteSuccess(nameof(AfterDuelHudSetVisible));
            }
            catch (Exception ex) { HookFailed(nameof(AfterDuelHudSetVisible), ex); }
        }

        private static void BeforeDuelHudSetTwoVTwo(ref bool __0)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || !_duelOverrideEnabled || SiteDisabled(nameof(BeforeDuelHudSetTwoVTwo))) return;
                var preset = _duelConfig.ModePreset;
                if (preset != DuelModePreset.Vanilla) __0 = preset == DuelModePreset.TwoVTwo;
                SiteSuccess(nameof(BeforeDuelHudSetTwoVTwo));
            }
            catch (Exception ex) { HookFailed(nameof(BeforeDuelHudSetTwoVTwo), ex); }
        }

        private static void AfterDuelHudSetTwoVTwo(bool __0)
        {
            try
            {
                if (Nrfw.ProcessLifetime.IsQuitting) return;
                if (!_enabled || SiteDisabled(nameof(AfterDuelHudSetTwoVTwo))) return;
                _duelHudLastTwoVTwo = __0;
                if (_duelHudDiagnostics)
                {
                    var preset = _duelConfig.ModePreset;
                    int n = _twoVTwoLog.Observe(__0, preset);
                    if (n != 0) Write($"[duel-hud] SetTwoVTwoUiActive={__0}; preset={preset}{DuelHudLogPolicy.Budget(n)}");
                }
                SiteSuccess(nameof(AfterDuelHudSetTwoVTwo));
            }
            catch (Exception ex) { HookFailed(nameof(AfterDuelHudSetTwoVTwo), ex); }
        }
    }
}
