using System;
using System.Threading;
using Il2CppQuantum;

namespace PvpArena
{
    public sealed partial class PvpArenaMod
    {
        // Module B: Sacrament Gallows FFA Zone (3089636192571771173) & MoonGameFlags.Pvp / FriendlyFire safe control.
        private static readonly GameFlagToggleGuard FfaFlagGuard = new();

        private static volatile bool _ffaEnabled;
        private static volatile bool _ffaEnablePvpFlag = true;
        private static volatile bool _ffaEnableFriendlyFireFlag = true;
        private static volatile bool _ffaAllowGallowsZone = true;
        private static int _ffaSettingsRevision, _ffaAppliedRevision;
        private static volatile bool _ffaManualEngageRequested;
        private static volatile bool _ffaManualDisengageRequested;

        private static FreeForAllPVPDirector _manualFfaDirector;
        private static bool _manualFfaEngaged;
        private static int _observedGameFlags;
        private static bool _ffaFlagsObserved;
        private static string _ffaLastStatus = "inactive (vanilla preserved)";

        internal static bool FfaEnabled => _ffaEnabled;
        internal static bool FfaEnablePvpFlag => _ffaEnablePvpFlag;
        internal static bool FfaEnableFriendlyFireFlag => _ffaEnableFriendlyFireFlag;
        internal static bool FfaAllowGallowsZone => _ffaAllowGallowsZone;
        internal static bool FfaManualEngaged => _manualFfaEngaged;
        internal static int ObservedGameFlags => _observedGameFlags;
        internal static string FfaLastStatus => _ffaLastStatus;

        internal static void SyncFfaConfigFromPrefs()
        {
            _ffaEnabled = PrefFfaEnabled?.Value ?? false;
            _ffaEnablePvpFlag = PrefFfaEnablePvpFlag?.Value ?? true;
            _ffaEnableFriendlyFireFlag = PrefFfaEnableFriendlyFireFlag?.Value ?? true;
            _ffaAllowGallowsZone = PrefFfaAllowGallowsZone?.Value ?? true;
            Interlocked.Increment(ref _ffaSettingsRevision);
        }

        internal static void SetFfaSettings(bool enabled, bool pvpFlag, bool friendlyFireFlag, bool allowGallowsZone)
        {
            bool wasEnabled = _ffaEnabled;
            _ffaEnabled = enabled;
            _ffaEnablePvpFlag = pvpFlag;
            _ffaEnableFriendlyFireFlag = friendlyFireFlag;
            _ffaAllowGallowsZone = allowGallowsZone;

            if (PrefFfaEnabled != null) PrefFfaEnabled.Value = enabled;
            if (PrefFfaEnablePvpFlag != null) PrefFfaEnablePvpFlag.Value = pvpFlag;
            if (PrefFfaEnableFriendlyFireFlag != null) PrefFfaEnableFriendlyFireFlag.Value = friendlyFireFlag;
            if (PrefFfaAllowGallowsZone != null) PrefFfaAllowGallowsZone.Value = allowGallowsZone;

            Interlocked.Increment(ref _ffaSettingsRevision);
            if (wasEnabled && !enabled && _manualFfaEngaged)
                _ffaManualDisengageRequested = true;
        }

        internal static void RequestManualFfaEngage(bool engage)
        {
            if (engage)
                _ffaManualEngageRequested = true;
            else
                _ffaManualDisengageRequested = true;
        }

        private static void ResetFfaStateOnShutdown()
        {
            FfaFlagGuard.Reset();
            _manualFfaDirector = null;
            _manualFfaEngaged = false;
            _ffaManualEngageRequested = false;
            _ffaManualDisengageRequested = false;
            Interlocked.Increment(ref _ffaSettingsRevision);
            _ffaFlagsObserved = false;
        }

        private static unsafe void TickFfaModule(Frame f)
        {
            // GameComponent requires initialized native globals. Never dereference the wrapper pointer.
            if (f._globals == null) return;
            GameData* game = f.GameComponent;
            if (game == null) return;
            int currentFlags = (int)game->Flags;
            _observedGameFlags = currentFlags;
            if (!_ffaFlagsObserved)
            {
                Write($"[ffa] GameComponent ready flags=0x{currentFlags:X}; enabled={_ffaEnabled}");
                _ffaFlagsObserved = true;
            }

            int revision = Volatile.Read(ref _ffaSettingsRevision);
            // Re-assert while enabled and the guard lost its baseline (pre-T-091 behaviour), plus every settings change.
            if (_ffaAppliedRevision != revision || (_ffaEnabled && !FfaFlagGuard.IsActive))
            {
                try { ApplyFfaFlags(game, currentFlags); }
                finally { _ffaAppliedRevision = revision; }
            }

            if (_ffaManualDisengageRequested)
            {
                _ffaManualDisengageRequested = false;
                DisengageManualFfa(f);
            }
            else if (_ffaManualEngageRequested)
            {
                _ffaManualEngageRequested = false;
                EngageManualFfa(f);
            }
        }

        private static unsafe void ApplyFfaFlags(GameData* game, int currentFlags)
        {
            int desiredFlags = FfaFlagGuard.Apply(currentFlags, _ffaEnabled, _ffaEnablePvpFlag, _ffaEnableFriendlyFireFlag);
            if (desiredFlags != currentFlags)
            {
                bool wantPvp = (desiredFlags & GameFlagToggleGuard.PvpBit) != 0;
                bool wantFf = (desiredFlags & GameFlagToggleGuard.FriendlyFireBit) != 0;
                game->Flags = (MoonGameFlags)desiredFlags;
                int afterFlags = (int)game->Flags;
                _observedGameFlags = afterFlags;
                _ffaLastStatus = _ffaEnabled
                    ? "ACTIVE (flags=0x" + afterFlags.ToString("X") + ", baseline=0x" + FfaFlagGuard.BaselineManagedBits.ToString("X") + ")"
                    : "RESTORED (flags=0x" + afterFlags.ToString("X") + ")";
                Write("[ffa] MoonGameFlags updated: 0x" + currentFlags.ToString("X") + " -> 0x" + afterFlags.ToString("X") +
                      "; ffaEnabled=" + _ffaEnabled + "; pvp=" + wantPvp + "; friendlyFire=" + wantFf +
                      "; hasBaseline=" + FfaFlagGuard.HasBaseline);
            }
            else
            {
                _ffaLastStatus = _ffaEnabled
                    ? "ACTIVE (flags already 0x" + currentFlags.ToString("X") + ")"
                    : "inactive (vanilla flags=0x" + currentFlags.ToString("X") + ")";
            }
        }

        private static void EngageManualFfa(Frame f)
        {
            var hero = GetLocalHeroRef();
            if (!hero.IsValid)
            {
                _ffaLastStatus = "manual FFA skipped: no local hero";
                Write("[ffa] manual engage skipped: no local hero bound");
                return;
            }

            if (!RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference charRef) || !charRef.IsValid)
            {
                _ffaLastStatus = "manual FFA skipped: no character ref";
                Write("[ffa] manual engage skipped: hero=" + hero.Raw + " has no RuntimeCharacterReference");
                return;
            }

            var strategy = FindAsset<FreeForAllPVPDirectorStrategyData>(f, PvpArenaPolicy.SacramentGallowsFfaZoneStrategyGuid);
            if (strategy == null)
            {
                _ffaLastStatus = "strategy 3089636192571771173 not loaded";
                Write("[ffa] manual engage skipped: sacramentAGallowsFFAZoneStrategy not found in QDB");
                return;
            }

            if (!_ffaEnabled)
                SetFfaSettings(true, _ffaEnablePvpFlag, _ffaEnableFriendlyFireFlag, _ffaAllowGallowsZone);

            _manualFfaDirector ??= new FreeForAllPVPDirector(new AssetRefFreeForAllPVPDirectorStrategyData
            {
                Id = new AssetGuid { Value = PvpArenaPolicy.SacramentGallowsFfaZoneStrategyGuid }
            });
            _manualFfaDirector.OnCharacterEngaged(f, charRef);
            _manualFfaEngaged = true;
            _ffaLastStatus = "MANUAL FFA ENGAGED (char=" + charRef.Index + ")";
            Write("[ffa] manual FreeForAllPVPDirector.OnCharacterEngaged char=" + charRef.Index +
                  "; hero=" + hero.Raw + "; strategy=" + PvpArenaPolicy.SacramentGallowsFfaZoneStrategyGuid);
        }

        private static void DisengageManualFfa(Frame f)
        {
            if (!_manualFfaEngaged || _manualFfaDirector == null)
            {
                _manualFfaEngaged = false;
                return;
            }

            var hero = GetLocalHeroRef();
            if (hero.IsValid && RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference charRef) && charRef.IsValid)
            {
                _manualFfaDirector.OnCharacterDisengaged(f, charRef);
                Write("[ffa] manual FreeForAllPVPDirector.OnCharacterDisengaged char=" + charRef.Index + "; hero=" + hero.Raw);
            }
            _manualFfaEngaged = false;
            _ffaLastStatus = "manual FFA disengaged";
        }

        // ---- Module B Harmony callbacks ----

        private static bool BeforeFfaCharacterEngaged(FreeForAllPVPDirector __instance, Frame __0, RuntimeCharacterReference __1)
        {
            try
            {
                if (!_enabled || FfaTick.Disabled || __0 == null) return true;
                long strategyGuid = __instance != null ? __instance.StrategyData.Id.Value : 0L;
                if (PvpArenaPolicy.ShouldBlockFfaZone(_ffaEnabled, _ffaAllowGallowsZone, strategyGuid))
                {
                    if (__0.IsVerified)
                        Write("[ffa] Gallows zone engage blocked (conservative mode off): strategy=" + strategyGuid + "; char=" + __1.Index);
                    return false;
                }
            }
            catch (Exception ex) { HookFailed(nameof(BeforeFfaCharacterEngaged), ex); }
            return true;
        }

        private static void AfterFfaCharacterEngaged(FreeForAllPVPDirector __instance, Frame __0, RuntimeCharacterReference __1)
        {
            try
            {
                if (!_enabled || FfaTick.Disabled || __0 == null || !__0.IsVerified) return;
                long strategyGuid = __instance != null ? __instance.StrategyData.Id.Value : 0L;
                _ffaLastStatus = "Zone engaged char=" + __1.Index;
                Write("[ffa] FreeForAllPVPDirector.OnCharacterEngaged strategy=" + strategyGuid +
                      "; char=" + __1.Index + "; flags=0x" + _observedGameFlags.ToString("X"));
            }
            catch (Exception ex) { HookFailed(nameof(AfterFfaCharacterEngaged), ex); }
        }

        private static void AfterFfaCharacterDisengaged(FreeForAllPVPDirector __instance, Frame __0, RuntimeCharacterReference __1)
        {
            try
            {
                if (!_enabled || FfaTick.Disabled || __0 == null || !__0.IsVerified) return;
                long strategyGuid = __instance != null ? __instance.StrategyData.Id.Value : 0L;
                _ffaLastStatus = "Zone disengaged char=" + __1.Index;
                Write("[ffa] FreeForAllPVPDirector.OnCharacterDisengaged strategy=" + strategyGuid + "; char=" + __1.Index);
            }
            catch (Exception ex) { HookFailed(nameof(AfterFfaCharacterDisengaged), ex); }
        }
    }
}
