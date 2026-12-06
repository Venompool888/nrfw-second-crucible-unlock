using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    internal static class BrokenVowBossPolicy
    {
        internal struct ErrorBudget
        {
            private int _count;
            internal bool Exhausted => _count >= 3;
            internal void Record() => ++_count;
        }

        internal const long NpcGuid = 1859337488004007071L;
        internal const long EntityDataGuid = 1036483250223418352L;
        internal const long ControllerGuid = 663199988055217072L;
        internal const long ShieldNpcGuid = 4466022260611706444L;
        internal const long ShieldEntityDataGuid = 4019970076171318397L;
        internal const long ShieldControllerGuid = 2951324610637866988L;
        internal const long InstanceGuid = -1736484318L;
        internal const long DirectorStrategyGuid = 3763531183571783452L;
        internal const long WarrickDirectorStrategyGuid = 1379353382702939381L;
        internal const long BossRushExecutionerDirectorStrategyGuid = 3131818742681019273L;
        internal const int DirectorZoneGuid = 1129824205;

        internal const long HealthMultiplierNumerator = 7;
        internal const long HealthMultiplierDenominator = 4;
        internal const long DamageMultiplierNumerator = 23;
        internal const long DamageMultiplierDenominator = 20;
        internal const long BuildupThresholdMultiplier = 2;
        internal const long PoiseDefenseBonusRaw = 65536L;
        internal const long PoiseDamageBonusRaw = 32768L;

        // StatType constants from Quantum metadata.
        internal const int StatMaxHealth = 0;
        internal const int StatDamage = 11;
        internal const int StatPoiseDamage = 12;
        internal const int StatBuildupThresholdCoefficient = 50;
        internal const int StatPoiseDefense = 55;

        private static readonly Dictionary<string, string> LocalizedNames = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["颠覆者达拉克"] = "背誓人",
            ["福斯泰德達拉克"] = "破誓人",
            ["Falstead Darak"] = "Broken Vow",
            ["Général Darak"] = "Serment brisé",
            ["Darak Inesorabile"] = "Voto infranto",
            ["Darak el falstead"] = "Votivo quebrado",
            ["팰스테드 다락"] = "깨진 맹세",
            ["Фальстед Дарак"] = "Нарушенная Клятва",
            ["ファルステッド・ダラク"] = "破られた誓い",
            ["Darak Falstead"] = "Złamana Przysięga",
        };

        internal static bool Matches(bool runActive, long playlistGuid, long instanceGuid) =>
            runActive && FourthTrialPolicy.IsBossRushPlaylist(playlistGuid) && instanceGuid == InstanceGuid;

        internal static bool MatchesDirector(bool runActive, long playlistGuid, long strategyGuid) =>
            runActive && FourthTrialPolicy.IsBossRushPlaylist(playlistGuid) && strategyGuid == DirectorStrategyGuid;

        internal static long ScaleHealthRaw(long raw)
        {
            if (raw <= 0 || raw > long.MaxValue / HealthMultiplierNumerator) return raw;
            return raw * HealthMultiplierNumerator / HealthMultiplierDenominator;
        }

        internal static long ScaleDamageRaw(long raw)
        {
            if (raw <= 0 || raw > long.MaxValue / DamageMultiplierNumerator) return raw;
            return raw * DamageMultiplierNumerator / DamageMultiplierDenominator;
        }

        internal static long ScaleBuildupThresholdRaw(long raw)
        {
            if (raw <= 0 || raw > long.MaxValue / BuildupThresholdMultiplier) return raw;
            return raw * BuildupThresholdMultiplier;
        }

        internal static long AddPoiseDefenseRaw(long raw)
        {
            if (raw > long.MaxValue - PoiseDefenseBonusRaw) return raw;
            return raw + PoiseDefenseBonusRaw;
        }

        internal static long AddPoiseDamageRaw(long raw)
        {
            if (raw > long.MaxValue - PoiseDamageBonusRaw) return raw;
            return raw + PoiseDamageBonusRaw;
        }

        internal static long ScaleStatRaw(int statType, long raw) => statType switch
        {
            StatMaxHealth => ScaleHealthRaw(raw),
            StatDamage => ScaleDamageRaw(raw),
            StatPoiseDamage => AddPoiseDamageRaw(raw),
            StatBuildupThresholdCoefficient => ScaleBuildupThresholdRaw(raw),
            StatPoiseDefense => AddPoiseDefenseRaw(raw),
            _ => raw
        };

        internal struct TargetFrameCache
        {
            private IntPtr _framePtr;
            private int _frameNumber;
            private bool _inTrial;
            private ulong _targetRaw;

            internal bool TryLookup(IntPtr framePtr, int frameNumber, ulong entityRaw, out bool knownInTrial, out bool? isTarget)
            {
                if (framePtr == IntPtr.Zero || framePtr != _framePtr || frameNumber != _frameNumber)
                {
                    knownInTrial = false;
                    isTarget = null;
                    return false;
                }
                knownInTrial = _inTrial;
                if (!_inTrial)
                {
                    isTarget = false;
                    return true;
                }
                if (_targetRaw != 0)
                {
                    isTarget = entityRaw == _targetRaw;
                    return true;
                }
                isTarget = null;
                return false;
            }

            internal void Record(IntPtr framePtr, int frameNumber, bool inTrial, ulong targetRaw)
            {
                _framePtr = framePtr;
                _frameNumber = frameNumber;
                _inTrial = inTrial;
                _targetRaw = inTrial ? targetRaw : 0;
            }
        }

        internal static string ResolveName(int zone, bool hasBoss, string original) =>
            zone == DirectorZoneGuid && hasBoss && original != null && LocalizedNames.TryGetValue(original, out var name)
                ? name : original;
    }
}
