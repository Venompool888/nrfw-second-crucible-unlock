using System;
using System.Collections.Generic;

namespace Arsenal
{
    /// <summary>
    /// T-126: pure decision logic for the EconomyAPI.GetUpgradeIngredientsItemValue level guard.
    /// Unreleased high-tier gear can carry an item level above its ItemUpgradeTemplateData
    /// entry count (16 in public 22928553); vanilla MoonDebug.LogError's on every rune/upgrade
    /// hover for those items and the error storm trips the native watchdog. The guard clamps the
    /// level argument to the template entry count. No Il2Cpp types here so tests can run it.
    /// </summary>
    internal static class ArsenalUpgradeCostPolicy
    {
        internal const int BreakerThreshold = 8;
        internal const int MaxClampLogLines = 32;
        internal const int UnknownTemplateEntryCount = -1;

        private const string Q = "Il2CppQuantum.";

        // Exact hook signature audited by tools/ArsenalHookAudit (RVA 0x05D63850 in public 22928553).
        // The return type is not used by the prefix; the audit prints the actual one.
        internal static readonly HookContract Hook = new(
            Q + "EconomyAPI", "GetUpgradeIngredientsItemValue", "System.Int32",
            new[] { Q + "IAssetResolutionContext", Q + "HeroItemData", "System.Int32" });

        /// <summary>Mirror of the vanilla error condition: <c>level - 1 &gt;= UpgradeLevels.Length</c>.</summary>
        internal static bool VanillaLogsTemplateError(int level, int templateEntryCount) =>
            templateEntryCount >= 0 && level - 1 >= templateEntryCount;

        /// <summary>
        /// Returns true and the clamped level when <paramref name="level"/> exceeds the template's
        /// entry count. An unknown count (template or array unresolved) never clamps; a count of
        /// zero or less clamps to 1. Levels at or below the cap (normal items) are untouched.
        /// </summary>
        internal static bool TryClampLevel(int level, int templateEntryCount, out int clamped)
        {
            clamped = level;
            if (templateEntryCount < 0) return false;
            int cap = templateEntryCount <= 0 ? 1 : templateEntryCount;
            if (level <= cap) return false;
            clamped = cap;
            return true;
        }
    }

    internal enum UpgradeCostDecision
    {
        Untouched,
        Clamped,
        BreakerOpen,
    }

    /// <summary>
    /// Thread-safe guard state: consecutive-exception breaker (process lifetime) and per-session
    /// clamp log dedupe (first clamp per item GUID, at most <see cref="ArsenalUpgradeCostPolicy.MaxClampLogLines"/>).
    /// </summary>
    internal sealed class ArsenalUpgradeCostState
    {
        private readonly object _gate = new();
        private readonly HashSet<long> _loggedGuids = new();
        private int _consecutiveFailures;
        private int _logLines;
        private int _session = int.MinValue;
        private bool _breakerOpen;

        internal bool BreakerOpen { get { lock (_gate) return _breakerOpen; } }
        internal int ConsecutiveFailures { get { lock (_gate) return _consecutiveFailures; } }
        internal int LogLines { get { lock (_gate) return _logLines; } }

        /// <summary>Clamp decision for one call. Never clamps once the breaker is open.</summary>
        internal UpgradeCostDecision Decide(int level, int templateEntryCount, out int newLevel)
        {
            newLevel = level;
            if (BreakerOpen) return UpgradeCostDecision.BreakerOpen;
            return ArsenalUpgradeCostPolicy.TryClampLevel(level, templateEntryCount, out newLevel)
                ? UpgradeCostDecision.Clamped
                : UpgradeCostDecision.Untouched;
        }

        /// <summary>A call that finished without an exception resets the consecutive-failure count.</summary>
        internal void RecordSuccess()
        {
            lock (_gate) _consecutiveFailures = 0;
        }

        /// <summary>Records one exception; returns true exactly once, when the breaker trips.</summary>
        internal bool RecordFailure()
        {
            lock (_gate)
            {
                if (_breakerOpen) return false;
                if (++_consecutiveFailures < ArsenalUpgradeCostPolicy.BreakerThreshold) return false;
                _breakerOpen = true;
                return true;
            }
        }

        /// <summary>Resets the per-session log dedupe when the session generation changes.</summary>
        internal void ObserveSession(int generation)
        {
            lock (_gate)
            {
                if (_session == generation) return;
                _session = generation;
                _loggedGuids.Clear();
                _logLines = 0;
            }
        }

        /// <summary>True for the first clamp of an item GUID in this session, until the line cap.</summary>
        internal bool ShouldLogClamp(long itemGuid)
        {
            lock (_gate)
            {
                if (_logLines >= ArsenalUpgradeCostPolicy.MaxClampLogLines) return false;
                if (!_loggedGuids.Add(itemGuid)) return false;
                ++_logLines;
                return true;
            }
        }
    }
}
