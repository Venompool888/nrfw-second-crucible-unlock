using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppInterop.Runtime;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;

namespace NRFW.WingedMother
{
    /// <summary>
    /// Zero-flicker native Boss HUD integration for The Winged Mother (T-175).
    /// Drives native <see cref="BossStatsView"/> with <see cref="SingleBossHealthBarStrategy"/> under
    /// synthetic negative zone ID <see cref="WingedMotherCatalog.WingedMotherZoneId"/>, hides the
    /// redundant overhead health bar on the active Boss, and never interferes with real native bosses.
    /// All 5 Harmony targets have verified UNIQUE RVAs in Steam public build 22928553.
    /// </summary>
    internal static class WingedMotherBossHud
    {
        private const string TraditionalChineseBossDisplayName = "飛翼母蟲";
        private const int ExpectedTrackedBossEntityOffset = 0x30;
        private const int UnityObjectCachedPtrOffset = 0x10;

        private static readonly WingedMotherCircuitBreaker Circuit = new("boss-hud", 5);

        private static int _unityMainThreadId;
        private static int _pendingReset;
        private static BossStatsView _lastBoundView;
        private static int _lastHudEncounterId = -1;
        private static ulong _lastBoundBossRaw;
        private static ulong _lastHiddenBossRaw;
        private static string _lastAppliedName;
        private static bool _hudActiveLogged;
        private static IntPtr _verifiedBossViewPtr;
        private static int _trackedBossFieldOffset = -1;
        private static bool _trackedBossFieldResolved;
        private static bool _trackedBossFieldInvalidLogged;
        private static bool _languageFallbackWarnLogged;

        internal static void InstallHooks(HarmonyLib.Harmony owner)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            _unityMainThreadId = Environment.CurrentManagedThreadId;

            WingedMotherLog.Patch(
                owner,
                typeof(BossStatsView),
                "UpdateHud",
                new[] { typeof(Frame), typeof(float), typeof(EntityRef) },
                typeof(WingedMotherBossHud),
                prefix: nameof(BeforeUpdateHud));

            WingedMotherLog.Patch(
                owner,
                typeof(NpcAPI),
                "IsBoss",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(WingedMotherBossHud),
                postfix: nameof(AfterIsBoss),
                expectedReturnType: typeof(bool));

            WingedMotherLog.Patch(
                owner,
                typeof(NpcEntityData),
                "ShouldShowHealthBar",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(WingedMotherBossHud),
                postfix: nameof(AfterNpcShouldShowHealthBar),
                expectedReturnType: typeof(bool));

            WingedMotherLog.Patch(
                owner,
                typeof(GenericNpcEntityData),
                "ShouldShowHealthBar",
                new[] { typeof(Frame), typeof(EntityRef) },
                typeof(WingedMotherBossHud),
                postfix: nameof(AfterGenericNpcShouldShowHealthBar),
                expectedReturnType: typeof(bool));

            WingedMotherLog.Patch(
                owner,
                typeof(BossBattleAPI),
                "GetFirstValidBossInZone",
                new[] { typeof(Frame), typeof(int) },
                typeof(WingedMotherBossHud),
                postfix: nameof(AfterGetFirstValidBossInZone),
                expectedReturnType: typeof(EntityRef));

            WingedMotherLog.Info("[boss-hud] installed 5 UNIQUE-RVA hooks (zone=" + WingedMotherCatalog.WingedMotherZoneId + ")");
        }

        /// <summary>
        /// Thread-safe session reset (may be called from Quantum SystemSetup.CreateSystems or main-thread deinit).
        /// Off-main-thread calls defer all static &amp; Unity state clearing to the next main-thread BeforeUpdateHud.
        /// </summary>
        internal static void ResetSession()
        {
            if (Environment.CurrentManagedThreadId != _unityMainThreadId)
            {
                Interlocked.Exchange(ref _pendingReset, 1);
                return;
            }

            Interlocked.Exchange(ref _pendingReset, 0);
            FlushResetOnMainThread();
        }

        private static void FlushResetOnMainThread()
        {
            BossStatsView bound = _lastBoundView;
            _lastBoundView = null;

            if (bound != null)
            {
                try
                {
                    if (bound.Pointer != IntPtr.Zero &&
                        (UnityEngine.Object)bound != null &&
                        bound.m_bossBattleZoneId == WingedMotherCatalog.WingedMotherZoneId)
                    {
                        bound.ReleaseViewStrategy();
                        bound.m_bossBattleZoneId = 0;
                    }
                }
                catch (Exception)
                {
                }
            }

            Circuit.Reset();
            _lastHudEncounterId = -1;
            _lastBoundBossRaw = 0UL;
            _lastHiddenBossRaw = 0UL;
            _lastAppliedName = null;
            _hudActiveLogged = false;
            _verifiedBossViewPtr = IntPtr.Zero;
            _languageFallbackWarnLogged = false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool BeforeUpdateHud(BossStatsView __instance, Frame __0, float __1, EntityRef __2)
        {
            if (Interlocked.Exchange(ref _pendingReset, 0) != 0)
                FlushResetOnMainThread();

            if (Circuit.IsTripped || __instance == null || __0 == null)
                return true;

            try
            {
                if (__instance.IsPvpOverride)
                    return true;

                int currentZone = __instance.m_bossBattleZoneId;

                // Real native overworld / Crucible bosses always take strict precedence.
                if (currentZone != 0 && currentZone != WingedMotherCatalog.WingedMotherZoneId)
                {
                    if (_lastBoundBossRaw != 0UL || _lastBoundView != null || _verifiedBossViewPtr != IntPtr.Zero)
                        ClearLocalBindingState();
                    return true;
                }

                bool hasSnapshot = WingedMotherSimulation.TryGetBossHudSnapshot(
                    out EntityRef bossEntity,
                    out float hpRatio,
                    out bool active,
                    out int encounterId);

                if (!hasSnapshot || !active || bossEntity.Raw == 0UL)
                {
                    if (currentZone == WingedMotherCatalog.WingedMotherZoneId)
                    {
                        __instance.ReleaseViewStrategy();
                        __instance.m_bossBattleZoneId = 0;
                        bool wasLogged = _hudActiveLogged;
                        ClearLocalBindingState();
                        if (wasLogged && WingedMotherConfig.Current.VerboseDiagnostics)
                            WingedMotherLog.Diag("boss-hud", "released synthetic strategy; vanilla fade-out active");
                    }
                    else if (_lastBoundBossRaw != 0UL || _lastBoundView != null || _verifiedBossViewPtr != IntPtr.Zero)
                    {
                        ClearLocalBindingState();
                    }
                    return true;
                }

                float safeHp = float.IsFinite(hpRatio) ? System.Math.Clamp(hpRatio, 0f, 1f) : 1f;
                SingleBossHealthBarStrategy strategy = __instance.m_currentViewStrategy != null
                    ? __instance.m_currentViewStrategy.TryCast<SingleBossHealthBarStrategy>()
                    : null;

                if (currentZone != WingedMotherCatalog.WingedMotherZoneId || strategy == null)
                {
                    __instance.ReleaseViewStrategy();
                    __instance.m_bossBattleZoneId = WingedMotherCatalog.WingedMotherZoneId;
                    _lastBoundView = __instance;

                    strategy = new SingleBossHealthBarStrategy();
                    __instance.m_currentViewStrategy = strategy;
                    strategy.Initialize(__instance, WingedMotherCatalog.WingedMotherZoneId, default);
                    strategy.UpdateTrackedEntity(bossEntity, safeHp, 0f, 0);

                    _lastBoundBossRaw = bossEntity.Raw;
                    _lastHudEncounterId = encounterId;
                    _lastAppliedName = null;
                    _verifiedBossViewPtr = IntPtr.Zero;
                    _hudActiveLogged = true;

                    if (WingedMotherConfig.Current.VerboseDiagnostics)
                    {
                        WingedMotherLog.Diag("boss-hud",
                            "initialized SingleBossHealthBarStrategy encounter=" + encounterId +
                            " boss=" + bossEntity.Raw.ToString(CultureInfo.InvariantCulture) +
                            " hp=" + safeHp.ToString("0.00", CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    bool hasTracked = TryReadTrackedBossState(strategy, out ulong trackedRaw, out _);
                    bool needsRebind = (hasTracked && trackedRaw != bossEntity.Raw) ||
                                       _lastBoundBossRaw != bossEntity.Raw ||
                                       _lastHudEncounterId != encounterId;
                    if (needsRebind)
                    {
                        strategy.UpdateTrackedEntity(bossEntity, safeHp, 0f, 0);
                        _lastBoundBossRaw = bossEntity.Raw;
                        _lastHudEncounterId = encounterId;
                        _lastAppliedName = null;
                        _verifiedBossViewPtr = IntPtr.Zero;

                        if (WingedMotherConfig.Current.VerboseDiagnostics)
                        {
                            WingedMotherLog.Diag("boss-hud",
                                "rebound tracked boss encounter=" + encounterId +
                                " boss=" + bossEntity.Raw.ToString(CultureInfo.InvariantCulture));
                        }
                    }
                }

                // Drives native HP fill, stagger bar, Wwise Boss HP RTPC, and BossStatsViewBlend(true, dt)
                // without calling BossBattleAPI.TryGetBossBattle.
                strategy.UpdateHud(__1);
                TryReadTrackedBossState(strategy, out _, out IntPtr boundViewPtr);
                if (boundViewPtr == IntPtr.Zero || boundViewPtr != _verifiedBossViewPtr)
                    ApplyBossDisplayName(__instance, boundViewPtr);

                // Skip native BossStatsView.UpdateHud teardown when TryGetBossBattle is false.
                return false;
            }
            catch (Exception ex)
            {
                Circuit.Record("update-hud", ex);
                return true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterIsBoss(Frame __0, EntityRef __1, ref bool __result)
        {
            if (Circuit.IsTripped || __result || __0 == null || __1.Raw == 0UL)
                return;

            try
            {
                if (WingedMotherSimulation.IsStandaloneWingedMotherBoss(__1))
                    __result = true;
            }
            catch (Exception ex)
            {
                Circuit.Record("is-boss", ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterNpcShouldShowHealthBar(Frame __0, EntityRef __1, ref bool __result)
        {
            HideBossOverheadHealthBar(__0, __1, ref __result, "npc-overhead");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGenericNpcShouldShowHealthBar(Frame __0, EntityRef __1, ref bool __result)
        {
            HideBossOverheadHealthBar(__0, __1, ref __result, "generic-overhead");
        }

        private static void HideBossOverheadHealthBar(Frame frame, EntityRef entity, ref bool result, string stage)
        {
            if (Circuit.IsTripped || !result || frame == null || entity.Raw == 0UL)
                return;

            try
            {
                if (!WingedMotherSimulation.IsStandaloneWingedMotherBoss(entity))
                    return;

                result = false;
                if (WingedMotherConfig.Current.VerboseDiagnostics && _lastHiddenBossRaw != entity.Raw)
                {
                    _lastHiddenBossRaw = entity.Raw;
                    WingedMotherLog.Diag("boss-hud",
                        "suppressed overhead health bar (" + stage + ") boss=" + entity.Raw.ToString(CultureInfo.InvariantCulture));
                }
            }
            catch (Exception ex)
            {
                Circuit.Record(stage, ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetFirstValidBossInZone(Frame __0, int __1, ref EntityRef __result)
        {
            if (Circuit.IsTripped || __0 == null || __1 != WingedMotherCatalog.WingedMotherZoneId)
                return;

            try
            {
                if (WingedMotherSimulation.TryGetBossHudSnapshot(out EntityRef bossEntity, out _, out bool active, out _) &&
                    active && bossEntity.Raw != 0UL)
                {
                    __result = bossEntity;
                }
            }
            catch (Exception ex)
            {
                Circuit.Record("first-valid-boss", ex);
            }
        }

        private static void ApplyBossDisplayName(BossStatsView view, IntPtr boundViewPtr)
        {
            var groups = view.ViewElementGroups;
            if (groups == null || groups.Count == 0)
                return;

            var group = groups[0];
            var label = group != null ? group.BossName : null;
            if (label == null || label.Pointer == IntPtr.Zero)
                return;

            string overrideName = WingedMotherConfig.Current.BossDisplayNameOverride;
            string currentText = label.text ?? "";
            bool hasBoundView = boundViewPtr != IntPtr.Zero;
            string desiredName;

            if (!string.IsNullOrWhiteSpace(overrideName))
            {
                desiredName = overrideName;
            }
            else
            {
                if (hasBoundView && !IsUnlocalizedOrBlankName(currentText))
                {
                    _verifiedBossViewPtr = boundViewPtr;
                    return;
                }

                desiredName = ResolveLocalizedFallbackDisplayName();
            }

            if (string.Equals(currentText, desiredName, StringComparison.Ordinal))
            {
                if (hasBoundView)
                    _verifiedBossViewPtr = boundViewPtr;
                return;
            }

            label.text = desiredName;
            if (hasBoundView)
                _verifiedBossViewPtr = boundViewPtr;
            if (WingedMotherConfig.Current.VerboseDiagnostics &&
                !string.Equals(_lastAppliedName, desiredName, StringComparison.Ordinal))
            {
                _lastAppliedName = desiredName;
                WingedMotherLog.Diag("boss-hud", "applied boss display name='" + desiredName + "' (prev='" + currentText + "')");
            }
        }

        private static bool IsUnlocalizedOrBlankName(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return true;

            string trimmed = text.Trim();
            return trimmed.StartsWith("npc", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.IndexOf("SpiderBat", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   trimmed.StartsWith("#", StringComparison.Ordinal);
        }

        private static void ClearLocalBindingState()
        {
            _lastBoundView = null;
            _lastBoundBossRaw = 0UL;
            _lastHudEncounterId = -1;
            _lastAppliedName = null;
            _verifiedBossViewPtr = IntPtr.Zero;
            _hudActiveLogged = false;
        }

        private static bool EnsureTrackedBossFieldOffset()
        {
            if (_trackedBossFieldResolved)
                return _trackedBossFieldOffset == ExpectedTrackedBossEntityOffset;

            _trackedBossFieldResolved = true;
            try
            {
                RuntimeHelpers.RunClassConstructor(typeof(SingleBossHealthBarStrategy).TypeHandle);
                FieldInfo fieldInfo = typeof(SingleBossHealthBarStrategy).GetField(
                    "NativeFieldInfoPtr_m_trackedBossEntity",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (fieldInfo?.GetValue(null) is IntPtr nativeFieldPtr && nativeFieldPtr != IntPtr.Zero)
                {
                    int offset = (int)IL2CPP.il2cpp_field_get_offset(nativeFieldPtr);
                    if (offset == ExpectedTrackedBossEntityOffset)
                    {
                        _trackedBossFieldOffset = offset;
                        return true;
                    }

                    if (!_trackedBossFieldInvalidLogged)
                    {
                        _trackedBossFieldInvalidLogged = true;
                        WingedMotherLog.Warn("[boss-hud] unexpected SingleBossHealthBarStrategy.m_trackedBossEntity offset=0x" +
                            offset.ToString("X", CultureInfo.InvariantCulture) + " (expected 0x30); fail-closed");
                    }
                    return false;
                }
            }
            catch (Exception ex)
            {
                if (!_trackedBossFieldInvalidLogged)
                {
                    _trackedBossFieldInvalidLogged = true;
                    WingedMotherLog.Warn("[boss-hud] failed to resolve m_trackedBossEntity offset: " +
                        ex.GetType().Name + ": " + ex.Message);
                }
                return false;
            }

            if (!_trackedBossFieldInvalidLogged)
            {
                _trackedBossFieldInvalidLogged = true;
                WingedMotherLog.Warn("[boss-hud] NativeFieldInfoPtr_m_trackedBossEntity unavailable; fail-closed");
            }
            return false;
        }

        // Direct unmanaged read of SingleBossHealthBarStrategy.m_trackedBossEntity:
        //   +0x30: EntityRef Item1 (8 bytes)
        //   +0x38: CharacterView* Item2 (8 bytes; alive iff ptr != 0 && *(IntPtr*)(ptr + 0x10) != 0)
        // Avoids Il2CppInterop.Runtime.IL2CPP.PointerToValueGeneric<T> double-boxing bug on ValueTuple<EntityRef, CharacterView>.Item1
        // and eliminates per-frame IL2CPP ValueTuple boxing allocations.
        private static unsafe bool TryReadTrackedBossState(
            SingleBossHealthBarStrategy strategy,
            out ulong trackedRaw,
            out IntPtr boundViewPtr)
        {
            trackedRaw = 0UL;
            boundViewPtr = IntPtr.Zero;
            if (strategy == null || strategy.Pointer == IntPtr.Zero || !EnsureTrackedBossFieldOffset())
                return false;

            byte* basePtr = (byte*)strategy.Pointer;
            trackedRaw = *(ulong*)(basePtr + _trackedBossFieldOffset);
            IntPtr viewPtr = *(IntPtr*)(basePtr + _trackedBossFieldOffset + 8);
            if (viewPtr != IntPtr.Zero && *(IntPtr*)(viewPtr + UnityObjectCachedPtrOffset) != IntPtr.Zero)
                boundViewPtr = viewPtr;
            return true;
        }

        private static string ResolveLocalizedFallbackDisplayName()
        {
            // Match MaterialFromLanguage.Localize (0x08B7A821..0x08B7A853) via direct non-generic
            // SettingsData.Account.Language instead of private generic PlayerSettingOptions<Language>.GetIntValue().
            try
            {
                var account = Il2CppMoon.Forsaken.Core.SettingsData?.Account;
                if (account != null)
                {
                    Il2CppMoon.Forsaken.Language activeLang = account.Language;
                    if (activeLang == Il2CppMoon.Forsaken.Language.TraditionalChinese)
                        return TraditionalChineseBossDisplayName;
                    if (activeLang == Il2CppMoon.Forsaken.Language.SimplifiedChinese)
                        return WingedMotherCatalog.ResolveBossDisplayName(useEnglish: false);
                    if (activeLang >= Il2CppMoon.Forsaken.Language.English && activeLang <= Il2CppMoon.Forsaken.Language.Polish)
                        return WingedMotherCatalog.ResolveBossDisplayName(useEnglish: true);

                    string steamLang = account.LastKnownSteamLanguage;
                    if (!string.IsNullOrWhiteSpace(steamLang))
                    {
                        if (steamLang.Equals("tchinese", StringComparison.OrdinalIgnoreCase))
                            return TraditionalChineseBossDisplayName;
                        if (steamLang.Equals("schinese", StringComparison.OrdinalIgnoreCase))
                            return WingedMotherCatalog.ResolveBossDisplayName(useEnglish: false);
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_languageFallbackWarnLogged)
                {
                    _languageFallbackWarnLogged = true;
                    WingedMotherLog.Warn("[boss-hud] SettingsData.Account.Language read failed; using system fallback: " +
                        ex.GetType().Name + ": " + ex.Message);
                }
            }

            try
            {
                SystemLanguage lang = Application.systemLanguage;
                if (lang == SystemLanguage.ChineseTraditional)
                    return TraditionalChineseBossDisplayName;
                if (lang == SystemLanguage.Chinese || lang == SystemLanguage.ChineseSimplified)
                    return WingedMotherCatalog.ResolveBossDisplayName(useEnglish: false);
                return WingedMotherCatalog.ResolveBossDisplayName(useEnglish: true);
            }
            catch (Exception)
            {
                string uiName = CultureInfo.CurrentUICulture.Name;
                if (uiName.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                    uiName.Equals("zh-HK", StringComparison.OrdinalIgnoreCase) ||
                    uiName.Equals("zh-MO", StringComparison.OrdinalIgnoreCase) ||
                    uiName.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
                {
                    return TraditionalChineseBossDisplayName;
                }
                return WingedMotherCatalog.ResolveBossDisplayName(
                    !uiName.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
            }
        }
    }
}
