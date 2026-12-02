using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace WorldExtras
{
    internal static unsafe class WhisperUpgradesModule
    {
        private static Action<string> _log;
        private static int _loadSyncLogs;
        private static int _contributeLogs;
        private static bool _loggedLocalizations;
        private static volatile bool _configPatched;

        internal static bool ConfigPatched => _configPatched;
        internal static int LoadSyncedCount => Volatile.Read(ref _loadSyncLogs);
        internal static int ContributedCount => Volatile.Read(ref _contributeLogs);

        internal static void Install(HarmonyLib.Harmony harmony, Action<string> log)
        {
            _log = log;
            _loadSyncLogs = 0;
            _contributeLogs = 0;
            _loggedLocalizations = false;

            Patch(
                harmony,
                typeof(SystemSetup),
                "CreateSystems",
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                prefix: nameof(BeforeCreateSystems),
                returns: typeof(Il2CppReferenceArray<SystemBase>));

            Patch(
                harmony,
                typeof(CerimWhisperData),
                "LoadPersistentData",
                new[]
                {
                    typeof(Frame),
                    typeof(IContentIntegrationContext),
                    typeof(EntityRef),
                    typeof(BaseEcsPersistentData),
                },
                prefix: nameof(BeforeLoadPersistentData));

            Patch(
                harmony,
                typeof(CerimWhisperAPI),
                "AddContributedItem",
                new[]
                {
                    typeof(Frame),
                    typeof(EntityRef),
                    typeof(CerimWhisperInstanceData).MakePointerType(),
                    typeof(WhisperUpgradeContributedItem),
                },
                prefix: nameof(BeforeAddContributedItem));

            Patch(
                harmony,
                typeof(WhisperUpgradeScreen),
                "OnEnable",
                Type.EmptyTypes,
                prefix: nameof(BeforeWhisperUpgradeScreenOnEnable));

            log("[whisper] hooks installed (4/4)");
        }

        private static void Patch(
            HarmonyLib.Harmony harmony,
            Type type,
            string name,
            Type[] args,
            string prefix = null,
            string postfix = null,
            Type returns = null)
        {
            var method = type.GetMethod(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                args,
                null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);

            var pre = prefix != null
                ? new HarmonyMethod(typeof(WhisperUpgradesModule).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static))
                : null;
            var post = postfix != null
                ? new HarmonyMethod(typeof(WhisperUpgradesModule).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static))
                : null;
            harmony.Patch(method, prefix: pre, postfix: post);
        }

        private static void BeforeCreateSystems(RuntimeConfig __0, SimulationConfig __1)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                _loadSyncLogs = 0;
                _contributeLogs = 0;
                _loggedLocalizations = false;
                EnsureSimulationConfigPatched(__1, "SystemSetup.CreateSystems");
            }
            catch (Exception e)
            {
                _log?.Invoke("[whisper] BeforeCreateSystems ERROR " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void BeforeLoadPersistentData(
            Frame __0,
            IContentIntegrationContext __1,
            EntityRef __2,
            BaseEcsPersistentData __3)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (__0 == null) return;
            try
            {
                if (__0.Game != null && !__0.Game.IsOffline) return;

                EnsureSimulationConfigPatched(__0.SimulationConfig, "CerimWhisperData.LoadPersistentData");

                var persisted = __3?.TryCast<CerimWhisperData.EcsPersistentData>();
                if (persisted == null) return;

                int unlockedMask = (int)persisted.UnlockedFeatures;
                bool isPrimary = false;
                try { isPrimary = CerimWhisperAPI.IsPrimaryWhisper(__0, __2); }
                catch { isPrimary = false; }

                int maxLevel = __0.SimulationConfig?.WhisperUpgrades?.ItemValueExpPerLevel?.Length
                    ?? WorldExtrasPolicy.DefaultExpPerLevelRaw.Length;
                int minLevel = WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures(unlockedMask, isPrimary, maxLevel);
                if (persisted.Level < minLevel)
                {
                    int oldLevel = persisted.Level;
                    persisted.Level = minLevel;
                    if (Interlocked.Increment(ref _loadSyncLogs) <= 32)
                    {
                        _log?.Invoke(
                            "[whisper] synced persisted level entity=" + __2.Raw +
                            " level " + oldLevel + "->" + minLevel +
                            " unlocked=" + WorldExtrasPolicy.FormatFeatureMask(unlockedMask) +
                            " isPrimary=" + isPrimary);
                    }
                }
            }
            catch (Exception e)
            {
                _log?.Invoke("[whisper] BeforeLoadPersistentData ERROR " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool BeforeAddContributedItem(
            Frame __0,
            EntityRef __1,
            CerimWhisperInstanceData* __2,
            WhisperUpgradeContributedItem __3)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            if (__0 == null || __2 == null) return true;
            try
            {
                // Online safety: never alter simulation behavior in non-offline sessions.
                if (__0.Game != null && !__0.Game.IsOffline) return true;

                EnsureSimulationConfigPatched(__0.SimulationConfig, "CerimWhisperAPI.AddContributedItem");

                var upgrades = __0.SimulationConfig?.WhisperUpgrades;
                var expTable = upgrades?.ItemValueExpPerLevel;
                if (expTable == null || expTable.Length == 0) return true;

                var itemData = __0.Context?.ResourceManager?.GetAsset(__3.Item.Id)?.TryCast<HeroItemData>();
                if (itemData == null) return false;

                FP unitXp = CerimWhisperAPI.GetExpValueForItem(__0, itemData);
                int count = __3.Count > 0 ? __3.Count : 1;

                long addedRaw;
                try { addedRaw = checked(unitXp.RawValue * count); }
                catch (OverflowException) { addedRaw = long.MaxValue; }

                var expRaw = new long[expTable.Length];
                for (int i = 0; i < expTable.Length; i++)
                    expRaw[i] = expTable[i].RawValue;

                int oldLevel = __2->Level;
                long oldExpRaw = __2->CurrentLevelExp.RawValue;
                LevelExpState next = WorldExtrasPolicy.AdvanceLevelAndExp(oldLevel, oldExpRaw, addedRaw, expRaw);

                __2->Level = next.Level;
                __2->CurrentLevelExp = new FP { RawValue = next.ExpRaw };

                if (Interlocked.Increment(ref _contributeLogs) <= 64)
                {
                    _log?.Invoke(
                        "[whisper] contributed whisper=" + __1.Raw +
                        " item=" + __3.Item.Id.Value +
                        " count=" + count +
                        " unitXp=" + FormatFp(unitXp.RawValue) +
                        " level " + oldLevel + "->" + next.Level +
                        " exp " + FormatFp(oldExpRaw) + "->" + FormatFp(next.ExpRaw));
                }
                return false;
            }
            catch (Exception e)
            {
                _log?.Invoke("[whisper] BeforeAddContributedItem ERROR " + e.GetType().Name + ": " + e.Message);
                return true;
            }
        }

        private static void BeforeWhisperUpgradeScreenOnEnable(WhisperUpgradeScreen __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (__instance == null) return;
            try
            {
                var vf = ViewFrame.Active;
                if (vf != null && !vf.IsDisposed)
                {
                    var frame = vf.GetQtn();
                    if (frame != null && (frame.Game == null || frame.Game.IsOffline))
                        EnsureSimulationConfigPatched(frame.SimulationConfig, "WhisperUpgradeScreen.OnEnable");
                }

                if (!_loggedLocalizations)
                {
                    _loggedLocalizations = true;
                    LogFeatureLocalizations(__instance.FeatureLocalizations);
                }
            }
            catch (Exception e)
            {
                _log?.Invoke("[whisper] BeforeWhisperUpgradeScreenOnEnable ERROR " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void EnsureSimulationConfigPatched(SimulationConfig config, string source)
        {
            if (config == null) return;
            var upgrades = config.WhisperUpgrades;
            if (upgrades == null)
            {
                _log?.Invoke("[whisper] (" + source + ") SimulationConfig.WhisperUpgrades is null; skipped");
                return;
            }

            WhisperTierSpec[] existingTiers = ReadExistingTiers(upgrades.FeatureTiers);
            long[] existingExp = ReadExistingExp(upgrades.ItemValueExpPerLevel);

            WhisperTierSpec[] targetTiers = WorldExtrasPolicy.BuildTargetTiers(existingTiers);
            int totalFeatures = 0;
            for (int i = 0; i < targetTiers.Length; i++)
                totalFeatures += targetTiers[i].Features.Length;
            long[] targetExp = WorldExtrasPolicy.BuildTargetExpPerLevel(existingExp, totalFeatures);

            string validationError = WorldExtrasPolicy.ValidateTierPlan(targetTiers, targetExp);
            if (validationError != null)
            {
                _log?.Invoke("[whisper] (" + source + ") ABORT invalid tier plan: " + validationError);
                return;
            }

            if (TiersMatch(existingTiers, targetTiers) && ExpMatches(existingExp, targetExp))
            {
                _configPatched = true;
                return;
            }

            _log?.Invoke(
                "[whisper] (" + source + ") BEFORE FeatureTiers=" + FormatTiers(existingTiers) +
                "; ItemValueExpPerLevel=" + FormatExpArray(existingExp) +
                "; RestEffects=" + FormatRestEffects(upgrades.RestEffects));

            var tiersList = upgrades.FeatureTiers;
            if (tiersList == null)
            {
                tiersList = new Il2CppSystem.Collections.Generic.List<SimulationConfig.WhisperUpgradesConfig.WhisperFeatureTier>();
                upgrades.FeatureTiers = tiersList;
            }
            tiersList.Clear();

            for (int i = 0; i < targetTiers.Length; i++)
            {
                WhisperTierSpec spec = targetTiers[i];
                var tier = new SimulationConfig.WhisperUpgradesConfig.WhisperFeatureTier();
                tier.AvailableAtWhisperLevel = spec.AvailableAtWhisperLevel;
                var arr = new Il2CppStructArray<WhisperFeatureUpgrades>(spec.Features.Length);
                for (int j = 0; j < spec.Features.Length; j++)
                    arr[j] = (WhisperFeatureUpgrades)spec.Features[j];
                tier.FeaturesAvailableInTier = arr;
                tiersList.Add(tier);
            }

            var newExp = new Il2CppStructArray<FP>(targetExp.Length);
            for (int i = 0; i < targetExp.Length; i++)
                newExp[i] = new FP { RawValue = targetExp[i] };
            upgrades.ItemValueExpPerLevel = newExp;
            _configPatched = true;

            _log?.Invoke(
                "[whisper] (" + source + ") AFTER  FeatureTiers=" + FormatTiers(ReadExistingTiers(upgrades.FeatureTiers)) +
                "; ItemValueExpPerLevel=" + FormatExpArray(ReadExistingExp(upgrades.ItemValueExpPerLevel)));
        }

        private static WhisperTierSpec[] ReadExistingTiers(
            Il2CppSystem.Collections.Generic.List<SimulationConfig.WhisperUpgradesConfig.WhisperFeatureTier> list)
        {
            if (list == null || list.Count == 0) return Array.Empty<WhisperTierSpec>();
            var specs = new WhisperTierSpec[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                var tier = list[i];
                if (tier == null)
                {
                    specs[i] = new WhisperTierSpec(0);
                    continue;
                }
                var arr = tier.FeaturesAvailableInTier;
                int len = arr != null ? arr.Length : 0;
                var flags = new int[len];
                for (int j = 0; j < len; j++)
                    flags[j] = (int)arr[j];
                specs[i] = new WhisperTierSpec(tier.AvailableAtWhisperLevel, flags);
            }
            return specs;
        }

        private static long[] ReadExistingExp(Il2CppStructArray<FP> arr)
        {
            if (arr == null || arr.Length == 0) return Array.Empty<long>();
            var values = new long[arr.Length];
            for (int i = 0; i < arr.Length; i++)
                values[i] = arr[i].RawValue;
            return values;
        }

        private static bool TiersMatch(WhisperTierSpec[] a, WhisperTierSpec[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i].AvailableAtWhisperLevel != b[i].AvailableAtWhisperLevel) return false;
                if (a[i].Features.Length != b[i].Features.Length) return false;
                for (int j = 0; j < a[i].Features.Length; j++)
                    if (a[i].Features[j] != b[i].Features[j]) return false;
            }
            return true;
        }

        private static bool ExpMatches(long[] a, long[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        private static string FormatTiers(WhisperTierSpec[] tiers)
        {
            if (tiers == null || tiers.Length == 0) return "[]";
            var sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < tiers.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("L").Append(tiers[i].AvailableAtWhisperLevel).Append(":{");
                for (int j = 0; j < tiers[i].Features.Length; j++)
                {
                    if (j > 0) sb.Append(',');
                    sb.Append(WorldExtrasPolicy.FormatFeatureMask(tiers[i].Features[j]));
                }
                sb.Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string FormatExpArray(long[] expRaw)
        {
            if (expRaw == null || expRaw.Length == 0) return "[]";
            var sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < expRaw.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(FormatFp(expRaw[i]));
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static string FormatRestEffects(
            Il2CppSystem.Collections.Generic.List<SimulationConfig.WhisperUpgradesConfig.WhisperRestEffects> list)
        {
            if (list == null) return "null";
            var sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                var entry = list[i];
                if (entry == null) { sb.Append("null"); continue; }
                int payloads = entry.Payloads != null ? entry.Payloads.Length : 0;
                sb.Append(WorldExtrasPolicy.FormatFeatureMask((int)entry.Upgrade))
                  .Append("(payloads=").Append(payloads).Append(')');
            }
            sb.Append(']');
            return sb.ToString();
        }

        private static void LogFeatureLocalizations(WhisperUpgradeScreen.WhisperFeatureLocalizations loc)
        {
            if (loc == null)
            {
                _log?.Invoke("[whisper] WhisperUpgradeScreen.FeatureLocalizations is null");
                return;
            }
            var entries = loc.m_featureLocalizations;
            if (entries == null)
            {
                _log?.Invoke("[whisper] WhisperUpgradeScreen.FeatureLocalizations.m_featureLocalizations is null");
                return;
            }
            var sb = new StringBuilder();
            sb.Append("[whisper] UI FeatureLocalizations count=").Append(entries.Count).Append(": ");
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                var e = entries[i];
                if (e == null) { sb.Append("null"); continue; }
                sb.Append(WorldExtrasPolicy.FormatFeatureMask((int)e.FeatureFlag))
                  .Append("(loc=").Append(e.Localization != null)
                  .Append(",icon=").Append(e.Icon != null).Append(')');
            }
            _log?.Invoke(sb.ToString());
        }

        private static string FormatFp(long raw)
        {
            double value = raw / (double)WorldExtrasPolicy.FpOne;
            return value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
