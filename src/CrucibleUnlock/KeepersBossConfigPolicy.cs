using System;

namespace CrucibleUnlock
{
    // Pure decisions and tuning rules for upgrading Fourth Trial Floor 1 Keepers Council members
    // into full Crucible Bosses without mutating shared Third Trial enemy profiles.
    // No game types; tested offline in RuntimePolicyTests.
    public static class KeepersBossConfigPolicy
    {
        // StatType constants from Quantum metadata.
        public const int StatMaxHealth = 0;
        public const int StatDamage = 11;
        public const int StatPoiseDamage = 12;
        public const int StatBuildupThresholdCoefficient = 50;
        public const int StatPoiseDefense = 55;

        // Stat scaling targeting ~9,528 combined HP across the 3-member council:
        // ss1 (~636.5 -> ~2,864), ss2 (~636.5 -> ~2,864), gs (950 -> 3,800).
        public const long SwordShieldHealthNumerator = 9;
        public const long SwordShieldHealthDenominator = 2;
        public const long GreatSwordHealthNumerator = 4;
        public const long GreatSwordHealthDenominator = 1;
        public const long DamageNumerator = 21;
        public const long DamageDenominator = 20; // +5% (below Floor 2 Broken Vow +15%)
        public const long BuildupThresholdMultiplier = 2; // x2 status resistance
        public const long PoiseDamageBonusRaw = 32768L;     // +0.5
        public const long PoiseDefenseBonusRaw = 32768L;    // +0.5

        public const int StandbyPoseWarmupFrames = 6;

        public static bool MatchesKeepersBossSpawner(
            bool keepersRouteActive,
            bool runInProgress,
            long sourcePlaylistGuid,
            long spawnerNpcGuid) =>
            keepersRouteActive &&
            runInProgress &&
            sourcePlaylistGuid == FourthTrialPolicy.PrivatePlaylistGuid &&
            spawnerNpcGuid == FourthKeepersPolicy.BossRoomSpawnerNpcGuid;

        public static long ScaleStatRaw(bool isGreatSword, int statType, long raw)
        {
            switch (statType)
            {
                case StatMaxHealth:
                {
                    long num = isGreatSword ? GreatSwordHealthNumerator : SwordShieldHealthNumerator;
                    long den = isGreatSword ? GreatSwordHealthDenominator : SwordShieldHealthDenominator;
                    if (raw <= 0 || raw > long.MaxValue / num) return raw;
                    return raw * num / den;
                }
                case StatDamage:
                    if (raw <= 0 || raw > long.MaxValue / DamageNumerator) return raw;
                    return raw * DamageNumerator / DamageDenominator;
                case StatPoiseDamage:
                    if (raw > long.MaxValue - PoiseDamageBonusRaw) return raw;
                    return raw + PoiseDamageBonusRaw;
                case StatBuildupThresholdCoefficient:
                    if (raw <= 0 || raw > long.MaxValue / BuildupThresholdMultiplier) return raw;
                    return raw * BuildupThresholdMultiplier;
                case StatPoiseDefense:
                    if (raw > long.MaxValue - PoiseDefenseBonusRaw) return raw;
                    return raw + PoiseDefenseBonusRaw;
                default:
                    return raw;
            }
        }

        // Prevent 3x full Boss Trace payouts: defer traces until the final council member falls.
        public static bool ShouldDropCouncilBossTraces(bool isKeepersBoss, bool hasOtherLivingCouncilMember) =>
            !isKeepersBoss || !hasOtherLivingCouncilMember;

        public static ulong[] FilterActiveBossRaws(ulong[] presentRaws, bool[] alive, bool[] standingBy)
        {
            if (presentRaws == null || alive == null || standingBy == null) return Array.Empty<ulong>();
            int len = presentRaws.Length;
            if (alive.Length < len) len = alive.Length;
            if (standingBy.Length < len) len = standingBy.Length;
            if (len <= 0) return Array.Empty<ulong>();

            var collected = new ulong[len];
            int count = CollectMatchingRaws(presentRaws, alive, standingBy, len, includeStandby: false, collected);
            if (count == 0)
                count = CollectMatchingRaws(presentRaws, alive, standingBy, len, includeStandby: true, collected);

            if (count == collected.Length) return collected;
            var trimmed = new ulong[count];
            Array.Copy(collected, trimmed, count);
            return trimmed;
        }

        private static int CollectMatchingRaws(ulong[] presentRaws, bool[] alive, bool[] standingBy, int len,
            bool includeStandby, ulong[] collected)
        {
            int count = 0;
            for (int i = 0; i < len; ++i)
            {
                ulong raw = presentRaws[i];
                if (raw == 0 || !alive[i] || standingBy[i] != includeStandby) continue;
                bool dup = false;
                for (int j = 0; j < count; ++j)
                {
                    if (collected[j] == raw) { dup = true; break; }
                }
                if (!dup) collected[count++] = raw;
            }
            return count;
        }

        public static bool HasOtherLivingMember(ulong victimRaw, ulong[] presentRaws, bool[] alive)
        {
            if (presentRaws == null || alive == null) return false;
            int len = presentRaws.Length < alive.Length ? presentRaws.Length : alive.Length;
            for (int i = 0; i < len; ++i)
            {
                ulong raw = presentRaws[i];
                if (raw != 0 && raw != victimRaw && alive[i]) return true;
            }
            return false;
        }

        public static bool ShouldFreezeStandbyAnimator(bool shouldStandby, bool hasWeaponEquipped, int evaluatedFrames) =>
            shouldStandby && hasWeaponEquipped && evaluatedFrames >= StandbyPoseWarmupFrames;

        public struct KeepersTargetCache
        {
            private IntPtr _framePtr;
            private int _frameNumber;
            private bool _inFourthTrial;
            private IntPtr _gamePtr;
            private long _spawnerHint;
            private ulong _e0, _e1, _e2;
            private bool _gs0, _gs1, _gs2;
            private int _count;
            private bool _allThreeVerifiedThisFrame;

            public bool TryLookupFrame(IntPtr framePtr, int frameNumber, out bool inFourthTrial)
            {
                if (framePtr != IntPtr.Zero && framePtr == _framePtr && frameNumber == _frameNumber)
                {
                    inFourthTrial = _inFourthTrial;
                    return true;
                }
                inFourthTrial = false;
                return false;
            }

            public void RecordFrame(IntPtr framePtr, int frameNumber, bool inFourthTrial)
            {
                if (framePtr != _framePtr || frameNumber != _frameNumber)
                    _allThreeVerifiedThisFrame = false;
                _framePtr = framePtr;
                _frameNumber = frameNumber;
                _inFourthTrial = inFourthTrial;
            }

            public bool TryLookupEntity(IntPtr gamePtr, long spawnerHint, ulong entityRaw, out bool isGreatSword, out bool fastMiss)
            {
                isGreatSword = false;
                fastMiss = false;
                if (gamePtr == IntPtr.Zero || gamePtr != _gamePtr || spawnerHint != _spawnerHint || entityRaw == 0)
                    return false;
                if (_count >= 1 && entityRaw == _e0) { isGreatSword = _gs0; return true; }
                if (_count >= 2 && entityRaw == _e1) { isGreatSword = _gs1; return true; }
                if (_count >= 3 && entityRaw == _e2) { isGreatSword = _gs2; return true; }
                if (_count >= 3 && _allThreeVerifiedThisFrame) fastMiss = true;
                return false;
            }

            public bool NeedsPresenceCheck(IntPtr gamePtr, long spawnerHint, out ulong e0, out ulong e1, out ulong e2)
            {
                e0 = _e0; e1 = _e1; e2 = _e2;
                return !_allThreeVerifiedThisFrame && _count >= 3 && gamePtr != IntPtr.Zero &&
                       gamePtr == _gamePtr && spawnerHint != 0 && spawnerHint == _spawnerHint;
            }

            public void MarkAllThreeVerified() => _allThreeVerifiedThisFrame = true;

            public void RecordKeeper(IntPtr gamePtr, long spawnerHint, ulong entityRaw, bool isGreatSword)
            {
                if (gamePtr == IntPtr.Zero || entityRaw == 0) return;
                if (gamePtr != _gamePtr || spawnerHint != _spawnerHint)
                {
                    _gamePtr = gamePtr;
                    _spawnerHint = spawnerHint;
                    _e0 = _e1 = _e2 = 0;
                    _gs0 = _gs1 = _gs2 = false;
                    _count = 0;
                    _allThreeVerifiedThisFrame = false;
                }
                if (entityRaw == _e0 || entityRaw == _e1 || entityRaw == _e2) return;
                if (_count == 0) { _e0 = entityRaw; _gs0 = isGreatSword; _count = 1; }
                else if (_count == 1) { _e1 = entityRaw; _gs1 = isGreatSword; _count = 2; }
                else if (_count == 2) { _e2 = entityRaw; _gs2 = isGreatSword; _count = 3; }
            }
        }

        public static string ResolveKeeperBossName(bool isGreatSword, string currentLabel, string uiCultureName)
        {
            string lang = DetectLanguage(currentLabel, uiCultureName);
            switch (lang)
            {
                case "zh-CN": return isGreatSword ? "守誓者 · 执剑卫" : "守誓者 · 执盾卫";
                case "zh-TW": return isGreatSword ? "守誓者 · 執劍衛" : "守誓者 · 執盾衛";
                case "ja": return isGreatSword ? "誓いの守護者・大剣衛" : "誓いの守護者・盾衛";
                case "ko": return isGreatSword ? "서약의 수호자 · 대검병" : "서약의 수호자 · 방패병";
                case "ru": return isGreatSword ? "Хранитель клятвы — Мечник" : "Хранитель клятвы — Щитоносец";
                case "fr": return isGreatSword ? "Garde-serment espadon" : "Garde-serment portebouclier";
                case "de": return isGreatSword ? "Eidwahrer-Großschwert" : "Eidwahrer-Schildträger";
                case "es": return isGreatSword ? "Guardián del Juramento mandoble" : "Guardián del Juramento escudero";
                case "it": return isGreatSword ? "Custode del Giuramento spadone" : "Custode del Giuramento scutifero";
                case "pt": return isGreatSword ? "Guardião do Juramento montante" : "Guardião do Juramento escudeiro";
                case "pl": return isGreatSword ? "Strażnik Przysięgi — Miecznik" : "Strażnik Przysięgi — Tarczownik";
                default: return isGreatSword ? "Oathkeeper Greatsword" : "Oathkeeper Shieldbearer";
            }
        }

        private static string DetectLanguage(string label, string uiCultureName)
        {
            if (!string.IsNullOrEmpty(label))
            {
                bool hasHan = false;
                bool hasTradHint = false;
                for (int i = 0; i < label.Length; ++i)
                {
                    char ch = label[i];
                    if ((ch >= '\u3040' && ch <= '\u30FF') || (ch >= '\u31F0' && ch <= '\u31FF'))
                        return "ja";
                    if ((ch >= '\uAC00' && ch <= '\uD7AF') || (ch >= '\u1100' && ch <= '\u11FF'))
                        return "ko";
                    if (ch >= '\u0400' && ch <= '\u04FF')
                        return "ru";
                    if (ch >= '\u4E00' && ch <= '\u9FFF')
                    {
                        hasHan = true;
                        if (ch == '劍' || ch == '衛' || ch == '戰' || ch == '雙' || ch == '體' || ch == '執' || ch == '殭' || ch == '屍')
                            hasTradHint = true;
                    }
                }
                if (hasHan)
                {
                    if (hasTradHint ||
                        (!string.IsNullOrEmpty(uiCultureName) &&
                         (uiCultureName.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                          uiCultureName.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase) ||
                          uiCultureName.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))))
                        return "zh-TW";
                    return "zh-CN";
                }
            }

            if (!string.IsNullOrEmpty(uiCultureName))
            {
                if (uiCultureName.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) ||
                    uiCultureName.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase) ||
                    uiCultureName.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase))
                    return "zh-TW";
                if (uiCultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh-CN";
                if (uiCultureName.StartsWith("ja", StringComparison.OrdinalIgnoreCase)) return "ja";
                if (uiCultureName.StartsWith("ko", StringComparison.OrdinalIgnoreCase)) return "ko";
                if (uiCultureName.StartsWith("ru", StringComparison.OrdinalIgnoreCase)) return "ru";
                if (uiCultureName.StartsWith("fr", StringComparison.OrdinalIgnoreCase)) return "fr";
                if (uiCultureName.StartsWith("de", StringComparison.OrdinalIgnoreCase)) return "de";
                if (uiCultureName.StartsWith("es", StringComparison.OrdinalIgnoreCase)) return "es";
                if (uiCultureName.StartsWith("it", StringComparison.OrdinalIgnoreCase)) return "it";
                if (uiCultureName.StartsWith("pt", StringComparison.OrdinalIgnoreCase)) return "pt";
                if (uiCultureName.StartsWith("pl", StringComparison.OrdinalIgnoreCase)) return "pl";
            }

            return "en";
        }
    }
}
