using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppQuantum;

namespace Arsenal
{
    public sealed partial class ArsenalMod
    {
        internal static int CurrentGeneration => Volatile.Read(ref _generation);
    }

    /// <summary>
    /// T-126: unreleased high-tier gear sold by the excavation plugins (serenity / maidensVoyage /
    /// glacialGreatshield shields, gutterpig gauntlet, fragileRebirthMedallion) can reach item
    /// level ~30 while its ItemUpgradeTemplateData.UpgradeLevels has 16 entries. The rune/upgrade
    /// UI calls EconomyAPI.GetUpgradeIngredientsItemValue on every hover, vanilla MoonDebug.LogError's
    /// each time, and the error storm trips the native watchdog. This prefix clamps the level
    /// argument to the item's own template entry count (count &lt;= 0 -> 1). It only reads the
    /// template: no shared asset, frame or save is written, and levels within the cap are untouched.
    /// After <see cref="ArsenalUpgradeCostPolicy.BreakerThreshold"/> consecutive exceptions it stops
    /// clamping and lets vanilla run.
    /// </summary>
    internal static class ArsenalUpgradeCostGuard
    {
        internal static volatile bool Enabled = true;

        private static readonly ArsenalUpgradeCostState State = new();
        private static Action<string> _log = _ => { };
        private static bool _hooksInstalled;

        internal static void InstallHooks(HarmonyLib.Harmony harmony, Action<string> log)
        {
            if (_hooksInstalled || harmony == null) return;
            _log = log ?? (_ => { });
            var hook = ArsenalUpgradeCostPolicy.Hook;
            try
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                var method = typeof(EconomyAPI).GetMethod(hook.Method, flags, null,
                    new[] { typeof(IAssetResolutionContext), typeof(HeroItemData), typeof(int) }, null);
                if (method == null)
                    throw new MissingMethodException(typeof(EconomyAPI).FullName, hook.Method);
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(ArsenalUpgradeCostGuard).GetMethod(
                    nameof(BeforeGetUpgradeIngredientsItemValue), BindingFlags.NonPublic | BindingFlags.Static)));
                _hooksInstalled = true;
                _log("upgrade-cost guard installed: EconomyAPI." + hook.Method + " prefix (returns " +
                     method.ReturnType.FullName + "); breaker=" + ArsenalUpgradeCostPolicy.BreakerThreshold +
                     " clampLogCap=" + ArsenalUpgradeCostPolicy.MaxClampLogLines);
            }
            catch (Exception e)
            {
                // The guard is protective only: a failed install leaves the vanilla path and the rest of Arsenal running.
                _log("upgrade-cost guard install FAILED (vanilla upgrade cost path unchanged) " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void BeforeGetUpgradeIngredientsItemValue(IAssetResolutionContext __0, HeroItemData __1, ref int __2)
        {
            // Template caps are >= 1, so level <= 1 can never be clamped: skip the lookup.
            if (!Enabled || __2 <= 1 || __0 == null || __1 == null || State.BreakerOpen) return;
            try
            {
                int requested = __2;
                int entries = ResolveTemplateEntryCount(__0, __1);
                if (State.Decide(requested, entries, out int clamped) == UpgradeCostDecision.Clamped)
                {
                    __2 = clamped;
                    State.ObserveSession(ArsenalMod.CurrentGeneration);
                    long itemGuid = __1.Guid.Value;
                    if (State.ShouldLogClamp(itemGuid))
                        _log("upgrade-cost clamp item=" + itemGuid + " level=" + requested + " -> " + clamped +
                             " (template entries=" + entries + ")");
                }
                State.RecordSuccess();
            }
            catch (Exception e)
            {
                if (State.RecordFailure())
                    _log("upgrade-cost guard BREAKER OPEN after " + ArsenalUpgradeCostPolicy.BreakerThreshold +
                         " consecutive exceptions; clamping stopped, vanilla upgrade cost path restored");
                ArsenalMod.Error("upgrade-cost-guard", e);
            }
        }

        // Read-only: HeroItemData.UpgradeTemplate.Get(context).UpgradeLevels.Length.
        private static int ResolveTemplateEntryCount(IAssetResolutionContext context, HeroItemData item)
        {
            var templateRef = item.UpgradeTemplate;
            if (templateRef.Id.Value == 0) return ArsenalUpgradeCostPolicy.UnknownTemplateEntryCount;
            var template = templateRef.Get(context);
            var levels = template?.UpgradeLevels;
            return levels == null ? ArsenalUpgradeCostPolicy.UnknownTemplateEntryCount : levels.Length;
        }
    }
}
