using System;
using System.Collections.Generic;

namespace Spectre
{
    internal enum SpectreCoopMode { Auto, On, Off }

    // Pure managed policy and hook contract table for NRFWSpectre.
    // Zero game/Unity/IL2CPP references so offline unit tests and PE metadata audit compile this file directly.
    internal static class SpectrePolicy
    {
        internal const string TargetBuildId = "22928553";
        internal const long ExpectedGameAssemblySize = 217805824L;
        internal const long ExpectedGlobalMetadataSize = 31206504L;

        internal const string InvisibilitySystemName = "InvisibilitySystem";
        internal static readonly string[] RequiredSystems = { InvisibilitySystemName };

        // Public Build 22928553 shipped-but-unreleased spectre utility rune (IsUtility=true).
        internal const long SpectreRuneGuid = 3603178977604993781L;
        internal const long SpectreActionGuid = 669495641523879933L;

        // Eleanor's restock tables (L2/L3 inherit L1, so L1/L4/L5/L6 cover every level once).
        internal static readonly (int Level, long Table)[] EleanorStockTables =
        {
            (1, 2158456436930729744L),
            (4, 1333443564544948874L),
            (5, 114373307671387212L),
            (6, 3395828812775541147L),
        };

        // Eleanor's restock activities (L1-L6) for live shelf top-up on already stocked offline worlds.
        internal static readonly (int Level, long Activity)[] EleanorRestockActivities =
        {
            (1, 1844235280710717142L),
            (2, 2798529980391566206L),
            (3, 2088651621857980134L),
            (4, 529959757935818788L),
            (5, 3300441053311872935L),
            (6, 2603510368564507464L),
        };

        // Ilaria L1 stock table: shipped unconditional rune row used as ConditionCollection template.
        internal const long IlariaLevel1StockTable = 924711130397017698L;

        internal const int ShelfSettleFrames = 300;        // ~5 s at 60 Hz after hero inventory becomes valid
        internal const int ShelfCheckIntervalFrames = 120; // ~2 s between retries for not-yet-loaded shelves
        internal const int MaxShelfFaults = 3;

        internal const float DefaultInvisibilityAlpha = 0.3f;
        internal const float DefaultFadeInDuration = 0.3f;
        internal const float DefaultFadeOutDuration = 0.2f;
        internal const int VisualFallbackGraceFrames = 8; // ~130 ms @ 60 FPS so native Quantum events resolve first

        // T-137 (ported from T-134): Cast animation duration parity (specialBuff downward sweep finishes by frame 63 = 1.05s),
        // Wwise Combat bank audio events, and smooth opacity fade-in curve.
        internal const long SpectreCastActivationDelayRaw = 68813L; // 1.05s in Q48.16 FP
        internal const uint WwiseEventMagicHealStart = 3929189440u;
        internal const uint WwiseEventArmSweepWhoosh = 4212704829u;
        internal const uint WwiseEventMagicBlink = 1918038552u;
        internal const float SpectreWhooshDelaySeconds = 0.683f;
        internal const float SpectreCastAudioTimeoutSeconds = 1.5f;
        internal const float DefaultSmoothFadeInDuration = 0.38f;
        internal const float MinSmoothFadeInDuration = 0.15f;
        internal const float MaxSmoothFadeInDuration = 1.50f;

        // Il2CppQuantum.HeroComponentFlags exact attack bits (public 22928553):
        internal const int HeroFlagExecutingWeaponSpecial = 0x04;
        internal const int HeroFlagExecutingWeaponAttack = 0x08;
        internal const int HeroFlagExecutingWeaponChargeAttack = 0x10;
        internal const int HeroFlagExecutingRunAttack = 0x20;
        internal const int HeroAttackBreakMask =
            HeroFlagExecutingWeaponSpecial |
            HeroFlagExecutingWeaponAttack |
            HeroFlagExecutingWeaponChargeAttack |
            HeroFlagExecutingRunAttack;

        // Il2CppQuantum.DamagePayloadResponseType.Taken = 2
        internal const int DamageResponseTaken = 2;

        internal static string[] MissingSystems(ICollection<string> present)
        {
            var missing = new List<string>();
            foreach (string name in RequiredSystems)
                if (present == null || !present.Contains(name)) missing.Add(name);
            return missing.ToArray();
        }

        // Strict co-op determinism guard: managed-dictionary persistent invisibility handoff writes
        // simulation state outside the Frame and must run only when the game is confirmed offline.
        internal static bool AllowPersistentHandoff(bool? isOffline) => isOffline == true;

        internal static bool ShouldBeginPersistentInvisibility(bool currentlyInvisible, bool alreadyPersistent) =>
            currentlyInvisible && !alreadyPersistent;

        internal static bool ShouldFinishLayerForPersistent(bool isPersistent) => isPersistent;

        internal static bool ShouldSkipCleanupForHandoff(bool isPersistent, bool handoffActive) =>
            isPersistent && handoffActive;

        internal static bool CanToggleOffPersistent(long timeInvisibleRaw, long minimumDurationRaw) =>
            timeInvisibleRaw >= Math.Max(0L, minimumDurationRaw);

        internal static long ComputeFocusDrainRaw(long drainPerSecondRaw, long deltaTimeRaw)
        {
            if (drainPerSecondRaw <= 0 || deltaTimeRaw <= 0) return 0L;
            long hi = (drainPerSecondRaw >> 16) * deltaTimeRaw;
            long lo = ((drainPerSecondRaw & 0xFFFFL) * deltaTimeRaw) >> 16;
            return hi + lo;
        }

        internal static bool HasEnoughFocusForDrain(long currentFocusRaw, long drainRaw, bool infiniteEnabled) =>
            infiniteEnabled || drainRaw <= 0 || currentFocusRaw >= drainRaw;

        internal static bool ShouldBreakOnDamage(
            bool breakOnDamage,
            int responseType,
            long amountTakenRaw,
            long poiseTakenRaw,
            long staggerTakenRaw) =>
            breakOnDamage &&
            responseType == DamageResponseTaken &&
            (amountTakenRaw > 0 || poiseTakenRaw > 0 || staggerTakenRaw > 0);

        internal static bool ShouldBreakOnAttack(
            bool breakOnAttack,
            int heroFlags,
            long timeInvisibleRaw,
            long minimumDurationRaw) =>
            breakOnAttack &&
            timeInvisibleRaw >= Math.Max(0L, minimumDurationRaw) &&
            (heroFlags & HeroAttackBreakMask) != 0;

        internal static bool IsExcludedVisualRendererType(string typeName) =>
            string.IsNullOrEmpty(typeName) ||
            string.Equals(typeName, "ParticleSystemRenderer", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(typeName, "TrailRenderer", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(typeName, "LineRenderer", StringComparison.OrdinalIgnoreCase) ||
            typeName.IndexOf("VFX", StringComparison.OrdinalIgnoreCase) >= 0 ||
            typeName.IndexOf("Decal", StringComparison.OrdinalIgnoreCase) >= 0;

        internal static bool ShouldApplyVisualFallback(bool wantInvisible, bool effectIsInvisible) =>
            wantInvisible != effectIsInvisible;

        internal static bool ShouldTriggerVisualFallback(bool wantInvisible, bool effectIsInvisible, int mismatchFrames) =>
            ShouldApplyVisualFallback(wantInvisible, effectIsInvisible) &&
            mismatchFrames >= VisualFallbackGraceFrames;

        internal static bool ShouldGuardEmptyTimeline(bool isInvisibilityActionView, bool useAsQAction, bool hasTimeline, bool hasEffectiveTimeline) =>
            isInvisibilityActionView && !useAsQAction && !hasTimeline && !hasEffectiveTimeline;

        internal static float ClampFadeInDuration(float seconds)
        {
            if (float.IsNaN(seconds)) return DefaultSmoothFadeInDuration;
            if (float.IsNegativeInfinity(seconds)) return MinSmoothFadeInDuration;
            if (float.IsPositiveInfinity(seconds)) return MaxSmoothFadeInDuration;
            return Math.Clamp(seconds, MinSmoothFadeInDuration, MaxSmoothFadeInDuration);
        }

        internal static float EvaluateFadeInAlpha(float elapsedSeconds, float durationSeconds, float startAlpha, float targetAlpha)
        {
            float duration = ClampFadeInDuration(durationSeconds);
            if (elapsedSeconds <= 0f) return startAlpha;
            if (elapsedSeconds >= duration) return targetAlpha;
            float t = Math.Clamp(elapsedSeconds / duration, 0f, 1f);
            float eased = 1f - (1f - t) * (1f - t);
            return startAlpha + (targetAlpha - startAlpha) * eased;
        }

        internal static bool ShouldPlayCastWhoosh(
            bool active,
            bool cancelled,
            bool alreadyPlayed,
            bool isPersistentInvisible,
            float elapsedSeconds) =>
            active && !cancelled && !alreadyPlayed && !isPersistentInvisible && elapsedSeconds >= SpectreWhooshDelaySeconds;

        // Per-activity shelf delivery gates (a confirmed purchase after delivery does not restock).
        internal static bool ShouldCheckShelfActivity(bool done, int faults) => !done && faults < MaxShelfFaults;

        internal static bool ShouldTopUpShelf(int currentCount, int wantedCount) => wantedCount > 0 && currentCount < wantedCount;

        // ---- Co-op safety policy -----------------------------------------------------------------
        internal const string DefaultCoopMode = "auto";

        internal static SpectreCoopMode ParseCoopMode(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "on": case "true": case "safe": return SpectreCoopMode.On;
                case "off": case "false": return SpectreCoopMode.Off;
                default: return SpectreCoopMode.Auto;
            }
        }

        internal static string CoopModeText(SpectreCoopMode mode) => mode.ToString().ToLowerInvariant();

        internal static bool IsCoopSafe(SpectreCoopMode mode, bool? offline) =>
            mode == SpectreCoopMode.On || (mode == SpectreCoopMode.Auto && offline != true);

        internal static bool SafeWhileUndecided(SpectreCoopMode mode) => mode != SpectreCoopMode.Off;

        // Eleanor restock tables are written at content init; omit when known online or forced safe.
        internal static bool AllowShopRows(SpectreCoopMode mode, bool? offline) =>
            mode == SpectreCoopMode.Off || (mode == SpectreCoopMode.Auto && offline != false);

        // Local-world shelf top-ups only run outside co-op safe mode.
        internal static bool AllowLocalWrites(SpectreCoopMode mode, bool? offline) => !IsCoopSafe(mode, offline);

        internal const int LogFlushIntervalMs = 500;
        internal const int LogFlushBatchThreshold = 64;

        internal static bool ShouldFlushLogBatch(int batchCount, bool force, long nowMs, long nextFlushMs) =>
            batchCount > 0 && (force || batchCount >= LogFlushBatchThreshold || nowMs >= nextFlushMs);

        internal static bool MatchesClassPointer(IntPtr actualClass, IntPtr expectedClass) =>
            actualClass != IntPtr.Zero && actualClass == expectedClass;

        internal const ulong DigestSeed = 14695981039346656037UL;

        internal static ulong Digest(string text)
        {
            ulong hash = DigestSeed;
            foreach (char c in text ?? "")
            {
                hash ^= (byte)(c & 0xFF);
                hash = unchecked(hash * 1099511628211UL);
                hash ^= (byte)(c >> 8);
                hash = unchecked(hash * 1099511628211UL);
            }
            return hash;
        }

        // ---- Harmony hook contract table (audited offline by tools/SpectreHookAudit) -------------
        internal static readonly (string Type, string Method, string[] Args, string Return)[] Hooks =
        {
            // Core lifecycle & simulation
            ("Il2CppQuantum.SystemSetup", "CreateSystems",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" },
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>"),
            ("Il2CppQuantum.EndOfFrameSystem", "Update",
                new[] { "Il2CppQuantum.Frame" }, "Void"),
            ("Il2CppQuantum.InitializeContentSystem", "OnInit",
                new[] { "Il2CppQuantum.Frame" }, "Void"),
            ("Il2CppQuantum.ActionData", "CanExecute",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppQuantum.InvisibilityActionData", "Execute",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppQuantum.InvisibilityActionData", "Update",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppPhoton.Deterministic.FP" }, "Void"),
            ("Il2CppQuantum.InvisibilityActionData", "HasFinished",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppQuantum.InvisibilityActionData", "PerformCleanup",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "System.Boolean" }, "Void"),
            ("Il2CppQuantum.InvisibilitySystem", "OnDamageResolved",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.Damage", "Il2CppQuantum.DamageResponse" }, "Void"),
            ("Il2CppQuantum.InvisibilitySystem", "OnPlayerDied",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.Damage", "Il2CppQuantum.DamageResponse", "System.Int32" }, "Void"),

            // Unity presentation (InvisibilityVisualEffect + empty-timeline guard)
            ("Il2CppMoon.Forsaken.HeroView", "OnEnable",
                Array.Empty<string>(), "Void"),
            ("Il2CppMoon.Forsaken.HeroView", "OnBoundToEntity",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "Void"),
            ("Il2CppMoon.Forsaken.InvisibilityVisualEffect", "OnInvisibilityActivated",
                new[] { "Il2CppQuantum.EventInvisibilityActivated" }, "Void"),
            ("Il2CppMoon.Forsaken.InvisibilityVisualEffect", "OnInvisibilityDeactivated",
                new[] { "Il2CppQuantum.EventInvisibilityDeactivated" }, "Void"),
            ("Il2CppMoon.Forsaken.TimelineActionView", "OnStartView",
                Array.Empty<string>(), "Void"),
            ("Il2CppMoon.Forsaken.TimelineActionView", "OnUpdateView",
                new[] { "System.Single" }, "Void"),
        };
    }
}
