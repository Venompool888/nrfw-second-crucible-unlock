using System;
using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using Il2CppQuantum;

namespace Arsenal
{
    // T-126: High-DropLevel unreleased gear (e.g. shield_serenity, shield_maidensVoyage) can spawn at
    // level 29+ while shipped ItemUpgradeTemplateData.UpgradeLevels only holds 16 entries (levels 1..16).
    // Hovering/slotting runes calls EconomyAPI.GetUpgradeIngredientsItemValue, which logs a MoonDebug.LogError
    // on every level > UpgradeLevels.Length and trips the native watchdog after repeated UI refreshes.
    internal static class ArsenalUpgradeCostGuard
    {
        private const int MaxConsecutiveErrors = 8;
        private const int MaxLoggedGuidsPerSession = 32;

        private static Action<string> _log;
        private static readonly ConcurrentDictionary<long, byte> LoggedGuids = new();
        private static int _loggedCount;
        private static int _consecutiveErrors;
        private static volatile bool _disabled;

        internal static void Install(HarmonyLib.Harmony harmony, Action<string> log)
        {
            _log = log;
            ResetSession();
            var method = typeof(EconomyAPI).GetMethod(
                "GetUpgradeIngredientsItemValue",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                null,
                new[] { typeof(IAssetResolutionContext), typeof(HeroItemData), typeof(int) },
                null);
            if (method == null)
                throw new MissingMethodException(typeof(EconomyAPI).FullName, "GetUpgradeIngredientsItemValue");

            harmony.Patch(
                method,
                prefix: new HarmonyMethod(typeof(ArsenalUpgradeCostGuard).GetMethod(
                    nameof(BeforeGetUpgradeIngredientsItemValue),
                    BindingFlags.NonPublic | BindingFlags.Static)));
        }

        internal static void ResetSession()
        {
            LoggedGuids.Clear();
            _loggedCount = 0;
            _consecutiveErrors = 0;
            _disabled = false;
        }

        internal static void BeforeGetUpgradeIngredientsItemValue(IAssetResolutionContext __0, HeroItemData __1, ref int __2)
        {
            if (_disabled || __2 <= 1 || __0 == null || __1 == null) return;
            try
            {
                var templateRef = __1.UpgradeTemplate;
                if (templateRef.Id.Value <= 0)
                {
                    _consecutiveErrors = 0;
                    return;
                }
                var template = templateRef.Get(__0);
                if (template == null)
                {
                    _consecutiveErrors = 0;
                    return;
                }
                var levels = template.UpgradeLevels;
                int cap = levels != null ? levels.Length : 0;
                int clamped = ArsenalPolicy.ClampUpgradeCostLevel(__2, cap);
                if (clamped != __2)
                {
                    int original = __2;
                    __2 = clamped;
                    long itemGuid = __1.Guid.Value;
                    if (_loggedCount < MaxLoggedGuidsPerSession && LoggedGuids.TryAdd(itemGuid, 0))
                    {
                        if (System.Threading.Interlocked.Increment(ref _loggedCount) <= MaxLoggedGuidsPerSession)
                            _log?.Invoke($"upgrade-cost clamped item={itemGuid} level={original}->{clamped} templateEntries={cap}");
                    }
                }
                _consecutiveErrors = 0;
            }
            catch (Exception e)
            {
                int streak = System.Threading.Interlocked.Increment(ref _consecutiveErrors);
                if (streak == 1)
                    _log?.Invoke("ERROR[upgrade-cost] " + e);
                if (streak >= MaxConsecutiveErrors && !_disabled)
                {
                    _disabled = true;
                    _log?.Invoke("DISABLED[upgrade-cost] after " + streak + " consecutive errors: " + e.GetType().Name);
                }
            }
        }
    }
}
