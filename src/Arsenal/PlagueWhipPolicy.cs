using System;
using System.Collections.Generic;

namespace Arsenal
{
    /// <summary>
    /// Pure-managed Plague Whip rules and tip-distance scaling helpers (ported from Exotics 0.1.1).
    /// Zero Unity/IL2CPP dependencies so ArsenalTests verifies them directly without vendor refs.
    /// </summary>
    internal static class PlagueWhipPolicy
    {
        internal static bool ShouldCopyDonorList(int targetCount, int donorCount) =>
            targetCount <= 0 && donorCount > 0;

        internal static long FocusAmountToFpRaw(int focusAmount)
        {
            if (focusAmount <= 0 || focusAmount > 500)
                throw new ArgumentOutOfRangeException(nameof(focusAmount), "Focus cost must be in 1..500.");
            return (long)focusAmount << 16;
        }

        internal static bool IsPlagueWhipView(long weaponDataGuid, string viewName) =>
            weaponDataGuid == ArsenalCatalog.PlagueWhipItemGuid ||
            weaponDataGuid == ArsenalCatalog.PlagueWhipOriginalPrefabWeaponDataGuid ||
            (!string.IsNullOrEmpty(viewName) && viewName.IndexOf("whipAView", StringComparison.OrdinalIgnoreCase) >= 0);

        internal static bool ShouldAddWhipRuneCompatibility(IReadOnlyList<int> compatibleClasses)
        {
            if (compatibleClasses == null || compatibleClasses.Count == 0) return false;
            for (int i = 0; i < compatibleClasses.Count; ++i)
            {
                if (compatibleClasses[i] == ArsenalCatalog.WeaponClassWhip) return false;
            }
            return true;
        }

        internal static bool ShouldAddWhipRiposteFinisher(IReadOnlyList<int> finisherClasses)
        {
            if (finisherClasses == null || finisherClasses.Count == 0) return false;
            bool hasSword = false;
            for (int i = 0; i < finisherClasses.Count; ++i)
            {
                int c = finisherClasses[i];
                if (c == ArsenalCatalog.WeaponClassWhip) return false;
                if (c == ArsenalCatalog.WeaponClassStraightSword) hasSword = true;
            }
            return hasSword;
        }

        internal static bool ShouldScaleWhipBladeCollider(long colliderIdGuid) =>
            colliderIdGuid == ArsenalCatalog.WeaponColliderBladeIdGuid;

        internal static float ComputeWhipEnchantmentLocalCenterY(float segmentLength) =>
            segmentLength * 0.5f;

        internal static float ComputeWhipEnchantmentScaleY(float segmentLength, float verticalOffset) =>
            MathF.Max(0.25f, segmentLength + verticalOffset);

        internal static bool ShouldApplyInnatePlagueVisual(int currentDamageSchool) =>
            currentDamageSchool == 0 || currentDamageSchool == ArsenalCatalog.DamageSchoolPhysical;

        internal static float ComputePlagueWhipTipMultiplier(float distanceMeters)
        {
            if (!float.IsFinite(distanceMeters) || distanceMeters < 0f)
                return 1.0f;
            float span = ArsenalCatalog.PlagueWhipTipMaxDist - ArsenalCatalog.PlagueWhipTipMinDist;
            if (span <= 1e-4f)
                return 1.0f;
            float t = Math.Clamp((distanceMeters - ArsenalCatalog.PlagueWhipTipMinDist) / span, 0f, 1f);
            return ArsenalCatalog.PlagueWhipTipMinMult + (ArsenalCatalog.PlagueWhipTipMaxMult - ArsenalCatalog.PlagueWhipTipMinMult) * t;
        }

        internal static long ScaleFpDamageRaw(long rawAmount, float multiplier)
        {
            if (rawAmount <= 0L || !float.IsFinite(multiplier) || multiplier <= 0f)
                return rawAmount;
            double scaled = Math.Round(rawAmount * (double)multiplier);
            const long minRaw = 1L << 16;
            const long maxRaw = (long)int.MaxValue << 16;
            if (!double.IsFinite(scaled))
                return rawAmount;
            if (scaled < minRaw) return minRaw;
            if (scaled > maxRaw) return maxRaw;
            return (long)scaled;
        }

        internal static bool ShouldApplyWhipTipBonus(
            int damageFlags,
            bool hasWeaponProxy,
            long weaponGuid,
            bool hasHeroProxy,
            bool isProjectileOrCascade)
        {
            if (!hasWeaponProxy || weaponGuid != ArsenalCatalog.PlagueWhipItemGuid || !hasHeroProxy || isProjectileOrCascade)
                return false;
            const int excludedFlags = ArsenalCatalog.DamageFlagContinuous | ArsenalCatalog.DamageFlagRangedAction | ArsenalCatalog.DamageFlagBackstab;
            return (damageFlags & excludedFlags) == 0;
        }
    }
}
