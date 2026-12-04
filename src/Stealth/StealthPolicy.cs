using System;
using System.Collections.Generic;
using System.Linq;

namespace Stealth
{
    internal enum StealthCoopMode { Auto, On, Off }

    internal enum RiposteWeaponArchetype { OneHanded, TwoHandedHeavy, DualOrLight }

    // Pure managed policy, mappings, and hook contract table.
    // Zero game/Unity/IL2CPP references so offline unit tests and PE metadata audit compile this file directly.
    internal static class StealthPolicy
    {
        internal const string Version = "0.1.0-t097.2";
        internal const string TargetBuildId = "22928553";
        internal const long ExpectedGameAssemblySize = 217805824L;
        internal const long ExpectedGlobalMetadataSize = 31206504L;

        // ---- Module A: InvisibilitySystem + spectre utility rune ---------------------------------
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

        // Eleanor's restock activities (L1-L6) for immediate shelf top-up on already stocked offline worlds.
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

        internal const string DefaultGrantCharacter = "";
        internal const int GrantSettleFrames = 300; // ~5 s at 60 Hz after hero inventory becomes valid

        internal static string[] MissingSystems(ICollection<string> present)
        {
            var missing = new List<string>();
            foreach (string name in RequiredSystems)
                if (present == null || !present.Contains(name)) missing.Add(name);
            return missing.ToArray();
        }

        internal static bool ListContains(string list, string name) =>
            !string.IsNullOrWhiteSpace(name) && Array.Exists((list ?? "").Split(','),
                s => string.Equals(s.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

        internal static bool ShouldGrantCharacter(string target, string granted) =>
            !string.IsNullOrWhiteSpace(target) && !ListContains(granted, target);

        internal static string AddCharacter(string list, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || ListContains(list, name)) return list ?? "";
            return string.IsNullOrWhiteSpace(list) ? name.Trim() : list.Trim() + "," + name.Trim();
        }

        internal static bool IsTargetCharacter(string target, string loaded) =>
            !string.IsNullOrWhiteSpace(target) &&
            string.Equals(target.Trim(), (loaded ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        internal static bool ShouldAwardSpectre(bool requested, bool verified, bool heroValid, int ownedCount) =>
            requested && verified && heroValid && ownedCount == 0;

        internal const float DefaultInvisibilityAlpha = 0.3f;
        internal const float DefaultFadeInDuration = 0.3f;
        internal const float DefaultFadeOutDuration = 0.2f;
        internal const int VisualFallbackGraceFrames = 8; // ~130 ms @ 60 FPS so native Quantum events resolve first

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

        internal static bool ShouldGuardEmptyTimeline(bool isInvisibilityActionView, bool hasTimeline, bool hasEffectiveTimeline) =>
            isInvisibilityActionView && !hasTimeline && !hasEffectiveTimeline;

        // ---- Module B: Sidling (wall sneak) + wall-tap + AI group alert radius -------------------
        // Quantum.PluginInstanceDebugFlags exact bit values (public 22928553):
        internal const int DebugFlagAutoSneaking = 0x01;
        internal const int DebugFlagSidling = 0x40;

        // Applies Sidling / AutoSneaking flag bits while preserving every other debug/control bit.
        internal static int ApplySneakingDebugFlags(int currentFlags, bool enableSidling, bool enableAutoSneaking)
        {
            int next = enableSidling ? (currentFlags | DebugFlagSidling) : (currentFlags & ~DebugFlagSidling);
            next = enableAutoSneaking ? (next | DebugFlagAutoSneaking) : (next & ~DebugFlagAutoSneaking);
            return next;
        }

        internal static int ApplyOwnedFlags(int before, int desired, ref int owned)
        {
            int next = (before & ~(owned & ~desired)) | desired;
            owned = (owned | ~before) & desired;
            return next;
        }

        internal sealed class Fault
        {
            internal int Total, Streak, Suppressed;
            private long _last;
            internal (bool First, int Summary) Record(long now)
            {
                ++Streak;
                if (++Total == 1) { _last = now; return (true, 0); }
                ++Suppressed;
                if (now - _last < 5000) return (false, 0);
                int summary = Suppressed; Suppressed = 0; _last = now;
                return (false, summary);
            }
        }

        internal const int AttemptLimit = 3, RetryInterval = 60;
        internal static bool ProbeDue(bool started, bool ready, int attempts, ref int wait) =>
            started && !ready && attempts < AttemptLimit && --wait <= 0;

        internal sealed record Target(long Epoch, IntPtr Game, ulong Hero, int Character, int Player = 0);
        internal static bool RequestMatches(Target request, Target current) =>
            request != null && request.Hero != 0 && request.Game != IntPtr.Zero && request == current;

        internal static bool GrantConfirmed(int before, bool added, int after) => before > 0 || (added && after > 0);

        internal const float DefaultGroupAlertRadiusMeters = 8.0f;
        internal const float MinGroupAlertRadiusMeters = 0.0f;
        internal const float MaxGroupAlertRadiusMeters = 30.0f;

        internal static float ClampGroupAlertRadius(float meters)
        {
            if (float.IsNaN(meters)) return DefaultGroupAlertRadiusMeters;
            if (float.IsPositiveInfinity(meters)) return MaxGroupAlertRadiusMeters;
            if (float.IsNegativeInfinity(meters) || meters <= MinGroupAlertRadiusMeters) return MinGroupAlertRadiusMeters;
            return Math.Clamp(meters, MinGroupAlertRadiusMeters, MaxGroupAlertRadiusMeters);
        }

        internal static long MetersToFpRaw(float meters)
        {
            float clamped = ClampGroupAlertRadius(meters);
            return (long)Math.Round(clamped * 65536.0);
        }

        // Only raises PerceptionData.GroupAlertRadius when the shipped value is 0 on a combat/perceptive non-critter AI.
        // Preserves any non-zero vanilla GroupAlertRadius and leaves critters or 0-meter configuration untouched.
        internal static long ComputeGroupAlertRadiusRaw(long currentRaw, bool hasAnyPerception, bool isCritter, float configuredMeters)
        {
            if (currentRaw > 0 || !hasAnyPerception || isCritter) return currentRaw;
            long target = MetersToFpRaw(configuredMeters);
            return target > 0 ? target : currentRaw;
        }

        // ---- Module C: Full melee weapon Riposte (FinisherType = 2) expansion --------------------
        internal const long HumanoidRiposteConfigGuid = 1329251254093988863L;
        internal const long BruiserRiposteConfigGuid = 2304334566342820840L;

        // The 5 shipped Riposte FinisherPairedActionData assets (FinisherType = 2, MaxDistance = 5.0m, FocusGain = 1.0):
        internal const long Riposte1HActionGuid = 104902765631653446L;
        internal const long HumanoidRiposte2HActionGuid = 2318195097741940609L;
        internal const long HumanoidRiposteDualActionGuid = 2825951577945949414L;
        internal const long BruiserRiposte2HActionGuid = 1087596668542963777L;
        internal const long BruiserRiposteDualActionGuid = 3891272045353697360L;

        internal static readonly long[] RequiredRiposteActionGuids =
        {
            Riposte1HActionGuid,
            HumanoidRiposte2HActionGuid,
            HumanoidRiposteDualActionGuid,
            BruiserRiposte2HActionGuid,
            BruiserRiposteDualActionGuid,
        };

        // Vanilla 8 weapon classes already present in humanoidRiposteFinisherConfig and bruiserRiposteFinisherConfig.
        internal static readonly int[] VanillaRiposteWeaponClasses = { 0, 1, 2, 3, 4, 5, 14, 17 };

        // All 29 melee WeaponClass enum values (including None=0 fallback) classified by weapon form.
        // Preserves the 8 vanilla mappings and extends to every remaining melee weapon class.
        internal static readonly (int WeaponClass, RiposteWeaponArchetype Archetype)[] MeleeRiposteClassification =
        {
            // One-handed melee (13 classes: 6 vanilla + 7 expanded)
            (0,  RiposteWeaponArchetype.OneHanded),       // None (fallback, vanilla)
            (1,  RiposteWeaponArchetype.OneHanded),       // StraightSword (vanilla)
            (2,  RiposteWeaponArchetype.OneHanded),       // CurvedSword (vanilla)
            (3,  RiposteWeaponArchetype.OneHanded),       // Wakizashi (vanilla)
            (4,  RiposteWeaponArchetype.OneHanded),       // Rapier (vanilla)
            (5,  RiposteWeaponArchetype.OneHanded),       // Spear (vanilla)
            (6,  RiposteWeaponArchetype.OneHanded),       // Club
            (7,  RiposteWeaponArchetype.OneHanded),       // Axe
            (8,  RiposteWeaponArchetype.OneHanded),       // Hammer
            (23, RiposteWeaponArchetype.OneHanded),       // Mace
            (25, RiposteWeaponArchetype.OneHanded),       // Wand
            (29, RiposteWeaponArchetype.OneHanded),       // Scepter
            (33, RiposteWeaponArchetype.OneHanded),       // Whip

            // Two-handed / heavy / polearm melee (10 classes: 1 vanilla + 9 expanded)
            (9,  RiposteWeaponArchetype.TwoHandedHeavy),  // Scythe
            (10, RiposteWeaponArchetype.TwoHandedHeavy),  // Halberd
            (11, RiposteWeaponArchetype.TwoHandedHeavy),  // BoStaff
            (12, RiposteWeaponArchetype.TwoHandedHeavy),  // GreatHammer
            (13, RiposteWeaponArchetype.TwoHandedHeavy),  // GreatAxe
            (14, RiposteWeaponArchetype.TwoHandedHeavy),  // GreatSword (vanilla)
            (15, RiposteWeaponArchetype.TwoHandedHeavy),  // CurvedGreatSword
            (16, RiposteWeaponArchetype.TwoHandedHeavy),  // GreatClub
            (24, RiposteWeaponArchetype.TwoHandedHeavy),  // Staff
            (34, RiposteWeaponArchetype.TwoHandedHeavy),  // Katana

            // Dual-wield / light / fist melee (6 classes: 1 vanilla + 5 expanded)
            (17, RiposteWeaponArchetype.DualOrLight),     // DoubleDagger (vanilla)
            (18, RiposteWeaponArchetype.DualOrLight),     // Gauntlet
            (19, RiposteWeaponArchetype.DualOrLight),     // Unarmed
            (22, RiposteWeaponArchetype.DualOrLight),     // Dagger
            (27, RiposteWeaponArchetype.DualOrLight),     // Knife
            (32, RiposteWeaponArchetype.DualOrLight),     // Nunchaku
        };

        // Ranged and non-melee offhand utility weapon classes intentionally excluded from melee Riposte expansion.
        // (28 is unassigned in Quantum.WeaponClass.)
        internal static readonly int[] ExcludedNonMeleeWeaponClasses =
        {
            20, // Bow
            21, // Greatbow
            26, // Torch
            30, // Crossbow
            31, // Orb
            35, // Tome
            36, // Pipe
            37, // Bowgun
        };

        internal static bool IsRiposteConfig(long guid) =>
            guid == HumanoidRiposteConfigGuid || guid == BruiserRiposteConfigGuid;

        internal static bool CompleteRiposteBaseline((int WeaponClass, long ActionGuid)[] pairs)
        {
            if (pairs == null || pairs.Length < VanillaRiposteWeaponClasses.Length) return false;
            var classes = new HashSet<int>();
            foreach (var p in pairs) if (p.ActionGuid <= 0 || !classes.Add(p.WeaponClass)) return false;
            return VanillaRiposteWeaponClasses.All(classes.Contains);
        }

        internal static bool TryClassifyMeleeWeapon(int weaponClass, out RiposteWeaponArchetype archetype)
        {
            foreach (var entry in MeleeRiposteClassification)
            {
                if (entry.WeaponClass == weaponClass)
                {
                    archetype = entry.Archetype;
                    return true;
                }
            }
            archetype = default;
            return false;
        }

        internal static long ResolveRiposteAction(bool isBruiser, int weaponClass)
        {
            if (!TryClassifyMeleeWeapon(weaponClass, out var archetype)) return 0;
            return archetype switch
            {
                RiposteWeaponArchetype.OneHanded => Riposte1HActionGuid,
                RiposteWeaponArchetype.TwoHandedHeavy => isBruiser ? BruiserRiposte2HActionGuid : HumanoidRiposte2HActionGuid,
                RiposteWeaponArchetype.DualOrLight => isBruiser ? BruiserRiposteDualActionGuid : HumanoidRiposteDualActionGuid,
                _ => 0,
            };
        }

        // Preserves every valid existing vanilla pair verbatim (no duplicates), then appends all missing melee
        // weapon classes in deterministic ascending WeaponClass order.
        internal static (int WeaponClass, long ActionGuid)[] BuildExpandedRipostePairs(
            bool isBruiser,
            IReadOnlyList<(int WeaponClass, long ActionGuid)> existingPairs)
        {
            var result = new List<(int WeaponClass, long ActionGuid)>();
            var seen = new HashSet<int>();
            if (existingPairs != null)
            {
                foreach (var pair in existingPairs)
                {
                    if (pair.ActionGuid <= 0) continue;
                    if (seen.Add(pair.WeaponClass)) result.Add(pair);
                }
            }
            foreach (var entry in MeleeRiposteClassification.OrderBy(e => e.WeaponClass))
            {
                if (seen.Contains(entry.WeaponClass)) continue;
                long action = ResolveRiposteAction(isBruiser, entry.WeaponClass);
                if (action <= 0) continue;
                seen.Add(entry.WeaponClass);
                result.Add((entry.WeaponClass, action));
            }
            return result.ToArray();
        }

        // ---- Co-op safety policy -----------------------------------------------------------------
        internal const string DefaultCoopMode = "auto";

        internal static StealthCoopMode ParseCoopMode(string text)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "on": case "true": case "safe": return StealthCoopMode.On;
                case "off": case "false": return StealthCoopMode.Off;
                default: return StealthCoopMode.Auto;
            }
        }

        internal static string CoopModeText(StealthCoopMode mode) => mode.ToString().ToLowerInvariant();

        internal static bool IsCoopSafe(StealthCoopMode mode, bool? offline) =>
            mode == StealthCoopMode.On || (mode == StealthCoopMode.Auto && offline != true);

        // Neither the shop nor a local grant is authorized until the game confirms offline.
        internal static bool AllowShopRows(StealthCoopMode mode, bool? offline) =>
            AllowLocalWrites(mode, offline);

        // Local-hero writes (Eleanor shelf top-up, one-shot grant_character) only run outside safe mode.
        internal static bool AllowLocalWrites(StealthCoopMode mode, bool? offline) => offline == true && mode != StealthCoopMode.On;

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

        // ---- Harmony hook contract table (audited offline by tools/StealthHookAudit) -------------
        internal static readonly (string Type, string Method, string[] Args, string Return)[] Hooks =
        {
            ("Il2CppQuantum.MoonQuantumGame", "OnDestroy", Array.Empty<string>(), "Void"),
            // Core lifecycle & Module A simulation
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

            // Module A Unity presentation (InvisibilityVisualEffect + empty-timeline guard)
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

            // Module B Sidling flags + wall-tap diagnostics + AI GroupAlertRadius
            ("Il2CppQuantum.PlayerControllerData", "OnUpdateEntityInstance",
                new[] { "Il2CppQuantum.Frame", "Il2CppPhoton.Deterministic.FP", "Il2CppQuantum.EntityRef" }, "Void"),
            ("Il2CppQuantum.AINoiseSystem", "OnSneakingWallTapPerformed",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "Void"),
            ("Il2CppQuantum.AiControllerData", "CreateBehaviorTree",
                new[] { "Il2CppQuantum.IAssetResolutionContext" }, "Il2CppQuantum.Tree"),

            // Module C Riposte lazy fallback guard
            ("Il2CppQuantum.FinisherWeaponConfig", "GetAction",
                new[] { "Il2CppQuantum.WeaponClass" }, "Il2CppQuantum.AssetRefFinisherPairedActionData"),
        };
    }
}
