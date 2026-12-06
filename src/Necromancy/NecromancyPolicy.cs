using System;
using System.Collections.Generic;
using System.Globalization;

namespace Necromancy
{
    internal enum StuckHoldMode { Vanilla, OffFollow, Never }

    internal sealed record MinionProfile(
        double? TeleportDistance = null, double? FollowStart = null, double? FollowStop = null,
        double? FormationRadius = null, double? EnemySearchRadius = null, double? FollowSpeed = null,
        double? AvoidRadius = null, double? AvoidSpeed = null, StuckHoldMode? StuckHold = null, double? Spacing = null);

    internal enum AssistReason { None, IdleMinion, LowHealth }

    // Pure data and decisions; no game types so the offline audit can compile this file alone.
    internal static class NecromancyPolicy
    {
        // ---- T-037 round 2 & T-065 deep-drop rescue (raw fixed point, 65536 = 1 m) ----------------------------
        internal const long SinkCorrectionMinDy = 65536;        // only minions more than 1 m below their owner
        internal const long SinkFeetProbeStart = 19661;         // feet probe: from 0.3 m above the feet, 1.0 m down
        internal const long SinkCorrectionMaxStart = 3 * 65536; // never probe from more than 3 m above the minion
        internal const long DeepDropRescueMinDy = 8L << 16;     // T-065: standing on a real floor >= 8 m below owner
        internal const double DeepDropRescueMaxHorizMeters = 20.0;

        internal static bool IsSinkCorrectionCandidate(long dyRaw, bool rising = false) => !rising && dyRaw > SinkCorrectionMinDy;

        internal static double HorizontalDistanceRaw(long ax, long az, long bx, long bz)
        {
            double dx = (bx - ax) / 65536.0, dz = (bz - az) / 65536.0;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        internal static bool IsDeepDropRescueCandidate(long dyRaw, double horizMeters) =>
            dyRaw >= DeepDropRescueMinDy && horizMeters >= 0.0 && horizMeters <= DeepDropRescueMaxHorizMeters;

        // Start at most 1 m above the owner's height (and at most 3 m above the minion): a roof over both is not a floor.
        internal static long SinkCorrectionProbeStart(long dyRaw) => Math.Min(SinkCorrectionMaxStart, dyRaw + 65536);

        // The floor found must be above the feet probe's reach and no higher than 1 m above the owner.
        internal static bool IsSinkCorrectionRise(long riseRaw, long dyRaw) =>
            riseRaw > SinkFeetProbeStart && riseRaw <= dyRaw + 65536;

        // ---- T-013 round 2: spacing rings ------------------------------------------------------------------
        // Native GetFormationPosition (0x05B4AF40, public 22928553): the follow point is the owner position plus
        // FormationRadius along the owner->minion bearing, rotated by the slot (slot 1/2 = +/-30 degrees, slot >= 3 =
        // (slot-4)*22.5 degrees at 1.5x radius). The minion walks until it is within FollowStopDistance of that point
        // (0x05B4A985). Shipped radius 2 / stop 2 put every minion's rest point in the same 2 m blob, and a rotated slot
        // on a radius above stop/0.6 never comes to rest (the point stays 30 degrees ahead). So spacing is radial:
        // every spaced minion uses slot 0 and gets a ring of its own, one personal radius after the other.
        // The ring only pulls inward: a minion closer than its ring keeps the radius it stands at (EffectiveRing), so
        // it is never sent outward into a wall. Minions that walk in behind their owner therefore stop one ring apart.
        internal const double SpacingOwnerClearance = 1.0;

        internal static double EffectiveRing(double horizontal, double baseRadius, double ring) =>
            ring <= baseRadius || double.IsNaN(horizontal) ? ring : Math.Clamp(horizontal, baseRadius, ring);

        // Ring radius per minion id, smallest personal radius innermost (ties by id). spacing <= 0 = not spaced.
        internal static Dictionary<ulong, double> AssignRings(IReadOnlyList<(ulong Id, double BaseRadius, double Spacing)> minions)
        {
            var order = new List<(ulong Id, double BaseRadius, double Spacing)>();
            foreach (var minion in minions)
                if (minion.Spacing > 0 && !double.IsNaN(minion.Spacing) && !double.IsInfinity(minion.Spacing)) order.Add(minion);
            order.Sort((a, b) => a.Spacing != b.Spacing ? a.Spacing.CompareTo(b.Spacing) : a.Id.CompareTo(b.Id));
            var rings = new Dictionary<ulong, double>();
            double previousRing = 0, previousSpacing = 0;
            for (int i = 0; i < order.Count; ++i)
            {
                var (id, baseRadius, spacing) = order[i];
                double floor = i == 0 ? SpacingOwnerClearance + spacing : previousRing + previousSpacing + spacing;
                double ring = Math.Max(double.IsNaN(baseRadius) ? 0 : baseRadius, floor);
                rings[id] = ring;
                previousRing = ring;
                previousSpacing = spacing;
            }
            return rings;
        }

        // Personal radius in meters when the profile has no spacing= key (interop EnemyType: Giant=1, Elite=2, Boss=3).
        internal static double DefaultSpacing(int? enemyType) => enemyType switch { 3 => 1.5, 1 => 1.2, 2 => 0.8, _ => 0.5 };
        internal static double SpacingOf(MinionProfile profile, int? enemyType) => profile?.Spacing ?? DefaultSpacing(enemyType);

        // Rest distance from the owner for a minion that walked in from outside its ring.
        internal static double RestDistance(double ring, double followStop) => ring + followStop;

        // FollowStartDistance for a ringed minion: never below the value it had, and always outside its rest distance,
        // so the native height pull-back and T-016 idle-follow do not treat a minion standing on its ring as away.
        internal static double RingFollowStart(double baseStart, double ring, double followStop) =>
            Math.Max(baseStart, RestDistance(ring, followStop) + 1.0);

        // ---- T-013 round 2: assist teleport ----------------------------------------------------------------
        // The owner fights alone when the hero is in combat (HeroComponent.IsSelfInCombat) and no minion is near.
        // A minion that is not fighting comes at once; when every minion is fighting, one comes only while the
        // owner's health is under the threshold. The closest candidate is taken.
        internal const double AssistFightingSeconds = 5, AssistRetargetSeconds = 2;

        internal static (int Index, AssistReason Reason) ChooseAssist(bool ownerInCombat, double? healthRatio, double healthThreshold,
            IReadOnlyList<(double Distance, bool Near, bool Fighting, bool Eligible)> minions, double secondsSinceLast, double cooldownSeconds)
        {
            if (!ownerInCombat || minions.Count == 0 || secondsSinceLast < cooldownSeconds) return (-1, AssistReason.None);
            int idle = -1, fighting = -1;
            for (int i = 0; i < minions.Count; ++i)
            {
                var minion = minions[i];
                if (minion.Near) return (-1, AssistReason.None);
                if (!minion.Eligible) continue;
                if (minion.Fighting) { if (fighting < 0 || minion.Distance < minions[fighting].Distance) fighting = i; }
                else if (idle < 0 || minion.Distance < minions[idle].Distance) idle = i;
            }
            if (idle >= 0) return (idle, AssistReason.IdleMinion);
            if (fighting >= 0 && healthRatio is double ratio && ratio < healthThreshold) return (fighting, AssistReason.LowHealth);
            return (-1, AssistReason.None);
        }

        internal static bool MinionFighting(long nowRaw, long? lastHitRaw) =>
            lastHitRaw is long hit && hit <= nowRaw && nowRaw - hit <= (long)(AssistFightingSeconds * 65536);

        // Near = close enough to find what attacks the owner (shipped EnemySearchRadius is 6 m) and on the same level.
        internal static bool AssistNear(double horizontal, double dy, double assistRadius) =>
            horizontal <= assistRadius && Math.Abs(dy) <= 3.0;

        // For AssistRetargetSeconds after an assist teleport the minion drops a target that is not around its owner
        // (native IsTargetStillValid has no distance check, so it would run straight back to the old fight).
        internal static double AssistTargetKeepRadius(double assistRadius) => Math.Max(assistRadius * 2, 12.0);
        internal static bool AssistDropsTarget(double targetToOwner, double keepRadius) => targetToOwner > keepRadius;

        internal static float ClampAssistRadius(float radius) => float.IsNaN(radius) ? 6f : Math.Clamp(radius, 2f, 30f);
        internal static float ClampAssistHealthRatio(float ratio) => float.IsNaN(ratio) ? 0.5f : Math.Clamp(ratio, 0f, 1f);
        internal static float ClampAssistCooldown(float seconds) => float.IsNaN(seconds) ? 6f : Math.Clamp(seconds, 1f, 120f);

        // Native FP health: ratio = Amount / MaxAmount; null when the values cannot be a health component.
        internal static double? HealthRatio(long amountRaw, long maxRaw) =>
            maxRaw <= 0 || amountRaw < 0 || amountRaw > maxRaw * 8 ? null : Math.Min(1.0, amountRaw / (double)maxRaw);

        internal static MinionProfile ParseMinionProfile(string text, ICollection<string> errors, string source = "")
        {
            var profile = new MinionProfile();
            foreach (string token in (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = token.IndexOf('=');
                if (equals < 0) { errors.Add(source + $"'{token}': expected key=value"); continue; }
                string key = token[..equals].Trim().ToLowerInvariant();
                string value = token[(equals + 1)..].Trim();
                double? Number(double? previous)
                {
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) &&
                        number >= 0 && number * 65536d < long.MaxValue) return number;
                    errors.Add(source + $"'{token}': expected a nonnegative number in FP range");
                    return previous;
                }
                if (key == "stuck")
                {
                    StuckHoldMode? mode = value.ToLowerInvariant() switch
                    {
                        "vanilla" => StuckHoldMode.Vanilla,
                        "offfollow" => StuckHoldMode.OffFollow,
                        "never" => StuckHoldMode.Never,
                        _ => null
                    };
                    if (mode.HasValue) profile = profile with { StuckHold = mode };
                    else errors.Add(source + $"'{token}': expected vanilla, offfollow or never");
                    continue;
                }
                profile = key switch
                {
                    "teleport" => profile with { TeleportDistance = Number(profile.TeleportDistance) },
                    "follow_start" => profile with { FollowStart = Number(profile.FollowStart) },
                    "follow_stop" => profile with { FollowStop = Number(profile.FollowStop) },
                    "formation_radius" => profile with { FormationRadius = Number(profile.FormationRadius) },
                    "enemy_search_radius" => profile with { EnemySearchRadius = Number(profile.EnemySearchRadius) },
                    "follow_speed" => profile with { FollowSpeed = Number(profile.FollowSpeed) },
                    "avoid_radius" => profile with { AvoidRadius = Number(profile.AvoidRadius) },
                    "avoid_speed" => profile with { AvoidSpeed = Number(profile.AvoidSpeed) },
                    "spacing" => profile with { Spacing = Number(profile.Spacing) },
                    _ => profile
                };
            }
            return profile;
        }

        internal static Dictionary<long, MinionProfile> ParseMinionProfileOverrides(string text, ICollection<string> errors)
        {
            var overrides = new Dictionary<long, MinionProfile>();
            foreach (string token in (text ?? "").Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = token.IndexOf(':');
                if (colon < 0 || !long.TryParse(token.AsSpan(0, colon), NumberStyles.Integer, CultureInfo.InvariantCulture, out long guid) || guid == 0)
                {
                    errors.Add($"'{token}': expected a nonzero decimal GUID followed by ':'");
                    continue;
                }
                overrides[guid] = ParseMinionProfile(token[(colon + 1)..], errors, FormattableString.Invariant($"npc:{guid} "));
            }
            return overrides;
        }

        internal static (string Name, MinionProfile Profile) SelectMinionProfile(long? guid, int? enemyType,
            IReadOnlyDictionary<string, MinionProfile> tiers, IReadOnlyDictionary<long, MinionProfile> overrides)
        {
            if (guid.HasValue && overrides.TryGetValue(guid.Value, out var profile))
                return (FormattableString.Invariant($"npc:{guid.Value}"), profile);
            // Interop EnemyType: Normal=0, Giant=1, Elite=2, Boss=3, Critters=4, PlotEnemy=5.
            string tier = enemyType switch { 1 => "giant", 2 => "elite", 3 => "boss", _ => "normal" };
            return (enemyType.HasValue ? tier : "default", tiers[tier]);
        }

        // A profile without stuck= (a tier or override that only sets distances) keeps the documented default, offfollow;
        // default(StuckHoldMode) is Vanilla, so GetValueOrDefault() would silently turn the hold off for that minion.
        internal static StuckHoldMode StuckModeOf(MinionProfile profile) => profile?.StuckHold ?? StuckHoldMode.OffFollow;

        // Per-minion stuck mode on top of the 0.16.1 hold rules: offfollow = those rules unchanged (default);
        // never = a following minion is held like an off-follow one (hits extend the hold); vanilla = no stuck hold.
        internal static bool ShouldHoldStuck(StuckHoldMode mode, bool following, bool withinRange, bool near,
            long heldRaw, int maxSeconds, long nowRaw, long? lastHitRaw) =>
            mode != StuckHoldMode.Vanilla &&
            ShouldHoldStuckTeleport(following && mode != StuckHoldMode.Never, withinRange, near, heldRaw, maxSeconds, nowRaw, lastHitRaw);

        // Public Build 22928553 rune items (staff/wand, CompatibleClasses [25, 24], ThomasApproved=true).
        internal const long RaiseMinionRune = 2160606268309502004;   // raiseMinion: fixed npcRisenWildlingSwordA
        internal const long ReviveRune = 565977864064423183;         // revive: UseCorpseNpcType=true
        internal const long HealMinionsRune = 4408421902141782894;   // healMinions: flat heal 50
        internal const long RaiseMinionAction = 22455697660660456;
        internal const long ReviveAction = 943531419627853566;

        // Tome of Healing (治疗宝典): WeaponStaticData offhand, HandType 4, ThomasApproved=false, no loot/vendor/recipe source.
        // Its .actions reuse the released Heal rune action 2452854199486692768; special is the light-shield parry data.
        internal const long TomeOfHealing = 3937520191132810478;
        internal const long TomeOfHealingArmamentGuid = 1468002652873386458L;
        internal const long SmallShieldParryActionGuid = 2429117898545971080L;

        // T-023 Necromancy Codex (死灵法典): runtime clone of Tome of Healing with an empty RuntimeArmament action selection.
        internal const long CodexItemGuid = unchecked((long)0xC000543032330001UL);
        internal const long CodexItemDataGuid = unchecked((long)0x8000543032330003UL);
        internal const long CodexArmamentGuid = unchecked((long)0xC000543032330004UL);
        internal const long CodexSelectionSeedId = unchecked((long)0x8000543032330005UL);

        // Released Heal rune (治疗), used as a known-good reference when logging the runtime rune table.
        internal const long ReleasedHealRune = 4384702748080131279;

        internal static readonly long[] RunedTome = { RaiseMinionRune, ReviveRune, HealMinionsRune };
        internal static readonly string[] RuneKeys = { "raiseMinion", "revive", "healMinions" };

        // Character that receives the one-shot items (save name, compared case-insensitively). Empty = any.
        internal const string DefaultTargetCharacter = "";   // empty = grant nothing until a character is configured

        internal static bool ListContains(string list, string name) =>
            !string.IsNullOrWhiteSpace(name) && System.Array.Exists((list ?? "").Split(','),
                s => string.Equals(s.Trim(), name.Trim(), System.StringComparison.OrdinalIgnoreCase));

        internal static bool ShouldGrantCharacter(string target, string granted) =>
            !string.IsNullOrWhiteSpace(target) && !ListContains(granted, target);

        internal static string AddCharacter(string list, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || ListContains(list, name)) return list ?? "";
            return string.IsNullOrWhiteSpace(list) ? name.Trim() : list.Trim() + "," + name.Trim();
        }

        internal static bool IsTargetCharacter(string target, string loaded) =>
            string.IsNullOrWhiteSpace(target) ||
            string.Equals(target.Trim(), (loaded ?? "").Trim(), System.StringComparison.OrdinalIgnoreCase);

        // Verified frames the hero must stay bound before the one-shot award (~5 s at 60 Hz).
        internal const int GrantSettleFrames = 300;

        internal const string CorpseMarkerSystem = "CorpseMarkerSystem";
        internal const string RaisedMinionSystem = "RaisedMinionSystem";
        internal static readonly string[] RequiredSystems = { CorpseMarkerSystem, RaisedMinionSystem };

        // Hooks the plugin installs: (declaring type, method, parameter types, return type).
        // Checked against interop metadata by tools/NecromancyHookAudit before any build is installed.
        internal static readonly (string Type, string Method, string[] Args, string Return)[] Hooks =
        {
            ("Il2CppQuantum.SystemSetup", "CreateSystems", new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" },
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>"),
            ("Il2CppQuantum.EndOfFrameSystem", "Update", new[] { "Il2CppQuantum.Frame" }, "Void"),
            ("Il2CppQuantum.InitializeContentSystem", "OnInit", new[] { "Il2CppQuantum.Frame" }, "Void"),
            ("Il2CppQuantum.RaiseMinionActionData", "CountActiveMinions", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Int32"),
            ("Il2CppQuantum.PlayerSerialization", "LoadHeroFromPlayerSerializedData",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.CharacterContents" }, "System.Boolean"),
            ("Il2Cpp.HeroItemDataAsset", "GetName", new string[0], "System.String"),
            ("Il2Cpp.HeroItemDataAsset", "GetDescription", new string[0], "System.String"),
            ("Il2CppQuantum.CorpseMarkerSystem", "Update", new[] { "Il2CppQuantum.Frame" }, "Void"),
            ("Il2CppQuantum.RaisedMinionSystem", "Update", new[] { "Il2CppQuantum.Frame" }, "Void"),
            ("Il2CppQuantum.RaiseMinionActionData", "Execute", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppQuantum.RaiseMinionActionData", "CanRaiseNearby", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppQuantum.HealMinionsActionData", "Execute", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppQuantum.RunesAPI+Weapon", "IsRuneCompatible", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.RuneData" }, "System.Boolean"),
            ("Il2CppQuantum.RaisedMinionSystem", "GetMinionFormationSlot", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef" }, "System.Int32"),
            ("Il2CppQuantum.RaisedMinionSystem", "IsTargetStillValid", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppMoon.Forsaken.RaisedMinionVisualEffect", "ApplyTintEffect", new string[0], "Void"),
            ("Il2CppMoon.Forsaken.RaisedMinionVisualEffect", "RemoveTintEffect", new string[0], "Void"),
            ("Il2CppMoon.Forsaken.RaisedMinionVisualEffect", "OnDisable", new string[0], "Void"),
            ("Il2CppMoon.Forsaken.EntityView", "BindToEntity", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppMoon.ViewSynchronization.EntityViewState" }, "Void"),
            ("Il2Cpp.CharacterBloodAmount", "AddBlood", new[] { "System.Single", "System.Boolean" }, "Void"),
            ("Il2CppQuantum.HealthSystem", "UpdateEnemyHealthRegen", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.HealthComponent*" }, "Void"),
            ("Il2CppQuantum.CorpseMarkerSystem", "OnNpcDied", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.Damage", "Il2CppQuantum.DamageResponse", "System.Int32" }, "Void"),
            ("Il2CppMoon.Forsaken.HeroView", "OnDamageResolved", new[] { "Il2CppQuantum.EventDamageResolved" }, "Void"),
            ("Il2CppMoon.Forsaken.CharacterViewEffects", "OnDamageResolved", new[] { "Il2CppQuantum.EventDamageResolved" }, "Void"),
            ("Il2CppQuantum.TeamUtils", "AreAllies", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            ("Il2CppQuantum.RunesAPI+Weapon", "IsRuneCompatible", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.WeaponComponent*", "Il2CppQuantum.HeroRuneData" }, "System.Boolean"),
            ("Il2CppQuantum.Frame+FrameEvents", "RaisedMinionTeleported",
                new[] { "Il2CppQuantum.EntityRef", "Il2CppPhoton.Deterministic.FPVector3", "Il2CppPhoton.Deterministic.FPVector3", "Il2CppQuantum.AssetGuid" },
                "Il2CppQuantum.EventRaisedMinionTeleported"),
            ("Il2CppQuantum.Frame+FrameEvents", "RaisedMinionSpawned",
                new[] { "Il2CppQuantum.EntityRef", "Il2CppPhoton.Deterministic.FPVector3", "Il2CppQuantum.AssetGuid" },
                "Il2CppQuantum.EventRaisedMinionSpawned"),
            ("Il2CppQuantum.AttachmentAPI", "ResolveNavDataAttachment", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "Il2CppQuantum.RuntimeNavigationData"),
            ("Il2CppQuantum.PathFollowingComponent", "SearchPath", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "Void"),
            // T-139: entities a raised minion spawns (Broken Vow's shield, Siren splits, Boomer worms) inherit nav data,
            // team, and RaisedMinionComponent; re-attaching a shield fires inlined inside ActionData.UpdateCustomEvents
            // (ActionEventId.ExecutionerAttachShield) and calls NpcSpawnerData.DestroyAllSpawnedMinions.
            ("Il2CppQuantum.SpawningAPI", "SpawnMinion",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.AssetRefNpcData", "System.Boolean" },
                "Il2CppQuantum.EntityRef"),
            ("Il2CppQuantum.AiControllerSystem", "OnMinionSpawnedByAction",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef", "Il2CppQuantum.AssetRefActionData" }, "Void"),
            ("Il2CppQuantum.ActionData", "UpdateCustomEvents",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "System.Int32" }, "Void"),
            ("Il2CppQuantum.NpcSpawnerData", "DestroyAllSpawnedMinions",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "Void"),
            ("Il2CppQuantum.CommandProcessingSystem", "ExecutePerformGesturePlayerCommand",
                new[] { "Il2CppQuantum.Frame", "System.Int32", "Il2CppQuantum.PerformGesturePlayerCommand" }, "Void"),
            ("Il2CppMoon.Forsaken.ParryActionView", "OnStartView", new string[0], "Void"),
            // T-025 round 2: Eleanor's rune screen accepts runes for the Gold, class-less Tome of Healing and Codex.
            ("Il2CppMoon.Forsaken.RuneScreen", "IsInspectingUniqueWeapon", new[] { "Il2CppQuantum.Frame", "System.Boolean" }, "System.Boolean"),
            ("Il2CppMoon.Forsaken.RuneScreen+__c__DisplayClass160_0", "_OnAsyncRequestsAreCompleted_b__0",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, "System.Boolean"),
            // T-030: the fourth trial's final reward chest gets the Codex once its loot is generated.
            ("Il2CppQuantum.LinkedContainerData", "Interact", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef" }, "Il2CppQuantum.ActionData"),
            // T-064: multiple boss-summon runes on the Codex clone raiseMinionView with the shipped raiseMinion GUID.
            ("Il2CppMoon.Forsaken.EntityView", "RegisterActionView", new[] { "Il2CppMoon.Forsaken.ActionView" }, "Void"),
            ("Il2CppMoon.Forsaken.HeroItemView", "RegisterActionView", new[] { "Il2CppMoon.Forsaken.ActionView" }, "Void"),
        };

        internal static bool IsDuplicateRaiseMinionAction(long actionGuid) => actionGuid == RaiseMinionAction;

        // Names of required systems absent from the created tree, in RequiredSystems order.
        internal static string[] Missing(System.Collections.Generic.ICollection<string> present)
        {
            var missing = new System.Collections.Generic.List<string>();
            foreach (string name in RequiredSystems) if (!present.Contains(name)) missing.Add(name);
            return missing.ToArray();
        }

        // A tint component that was tried this many times without one successful ApplyTintEffect is disabled.
        internal const int TintMaxFailedAttempts = 3;
        internal static bool ShouldRetryTint(int attempts, int successes) => successes > 0 || attempts < TintMaxFailedAttempts;

        // Shipped team assets (Assets/quantumAssetDatabase/teams). Players and PlayersNoFF differ only in HasFriendlyFire.
        internal const long TeamPlayers = 3356349825642775935;      // HasFriendlyFire = true
        internal const long TeamPlayersNoFF = 1448319240138723968;  // HasFriendlyFire = false
        internal const long TeamPets = 3854117583988179113;
        internal const long TeamEnemies = 370725232116713263;
        internal const string TeamModePlayersNoFF = "players_noff";
        internal const string TeamModeNative = "native";

        // Team a raised minion should be moved to, or 0 to leave it. Only a minion on the player team moves.
        internal static long MinionTeamTarget(string mode, long currentTeam) =>
            mode == TeamModePlayersNoFF && currentTeam == TeamPlayers ? TeamPlayersNoFF : 0;

        internal static string TeamName(long team) => team switch
        {
            TeamPlayers => "Players", TeamPlayersNoFF => "PlayersNoFF", TeamPets => "Pets", TeamEnemies => "Enemies", 0 => "none",
            _ => team.ToString(),
        };

        // T-139: what to do with an entity spawned by a raised minion (Broken Vow's shield, Siren splits, Boomer worms).
        // Native SpawningAPI.SpawnEntity (0x5B46770) adds UseNavDataComponent only from the creator's identity scope or
        // an active navmesh at the spawn point; AiControl.UpdateHelper.UpdateTargetMem (0x5F9B3D0) resolves it for the
        // AI entity unconditionally and throws every tick without it, which ends in the native watchdog quit.
        [Flags]
        internal enum SpawnedMinionFix { None = 0, Team = 1, Nav = 2, Kill = 4, Promote = 8 }

        internal static SpawnedMinionFix PlanSpawnedMinion(bool creatorRaised, bool spawnedRaised, bool joinTeam,
            long creatorTeam, long spawnedTeam, bool creatorHasNav, bool spawnedHasNav, bool navDiffers = false)
        {
            if (!creatorRaised || spawnedRaised) return SpawnedMinionFix.None;
            // Nothing adds UseNavDataComponent later (NavMeshTrackerSystem only reads it), so without a source the spawn
            // is removed rather than left to throw until the game quits.
            if (!spawnedHasNav && !creatorHasNav) return SpawnedMinionFix.Kill;
            var fix = SpawnedMinionFix.None;
            if (joinTeam)
            {
                fix |= SpawnedMinionFix.Promote;
                // Team 0 = no TeamComponent (or no team asset): nothing to write to.
                if (creatorTeam != 0 && spawnedTeam != 0 && spawnedTeam != creatorTeam) fix |= SpawnedMinionFix.Team;
            }
            if (creatorHasNav && (!spawnedHasNav || navDiffers)) fix |= SpawnedMinionFix.Nav;
            return fix;
        }

        // Global player active minion cap for new summons; splits and child spawns are never killed or blocked when >= 5.
        internal const int GlobalSummonCap = 5;

        internal static int EffectiveBossCount(int sameActionDirectCount, int totalAliveForOwner, int ruleMaxActive, int globalCap = GlobalSummonCap)
        {
            int direct = sameActionDirectCount < 0 ? 0 : sameActionDirectCount;
            if (globalCap > 0 && totalAliveForOwner >= globalCap)
                return Math.Max(direct, Math.Max(ruleMaxActive, 1));
            return direct;
        }

        // Native ExecutionerData.AttachShield (0x05A50D90, inlined into ActionData.UpdateCustomEvents 0x05B8CC50 for event 667)
        // dereferences SpawnerRefComponent -> NpcSpawnerComponent when ShieldAlive is true. Raised minions are spawned by
        // RaiseMinionActionData, not an NpcSpawner, so clean up child shield minions beforehand when no valid NpcSpawner is present.
        internal static bool NeedsAttachShieldCleanup(bool isRaisedMinion, bool hasValidNpcSpawner) =>
            isRaisedMinion && !hasValidNpcSpawner;

        // The shipped raise data has no minion lifetime; this is the plugin's default (0 = unlimited).
        internal const int DefaultMinionLifetimeSeconds = 600;   // maintainer 2026-11-26: 120 s was too short for boss rush

        internal const long MinionLandingFloorBand = 3L << 14; // 0.75 m in 16.16
        internal const long MinionLandingOwnerFootTolerance = 1L << 14;

        internal static bool NeedsMinionLandingCorrection(long targetY, long ownerY) =>
            ownerY - targetY > MinionLandingFloorBand;

        internal static bool IsOwnerOnMinionLandingFloor(long ownerY, long floorY) =>
            System.Math.Abs(ownerY - floorY) <= MinionLandingOwnerFootTolerance;

        internal static bool IsMinionLandingOnOwnerLevel(long hitY, long floorY) =>
            System.Math.Abs(hitY - floorY) <= MinionLandingFloorBand;

        // RaiseMinionActionData.MaxDistanceBeforeTeleport ships as 20 m; minions farther than that snap back to the
        // player. Maintainer 2026-11-26: at least 3x. <= 0 or NaN keeps the shipped value; capped at 50x.
        internal const float DefaultTeleportDistanceMultiplier = 3f;
        internal static long ScaledTeleportRaw(long nativeRaw, float multiplier)
        {
            if (float.IsNaN(multiplier) || multiplier <= 0f || nativeRaw <= 0) return nativeRaw;
            return (long)System.Math.Round(nativeRaw * (double)System.Math.Min(multiplier, 50f));
        }

        // T-010: which NPC raiseMinion summons. The shipped raise data (UseCorpseNpcType=false) always summons
        // npcRisenWildlingSwordA. Maintainer 2026-11-26: summon Warrick the Torn (world boss version), at most one,
        // still needs a corpse, no boss bar/phases. revive (UseCorpseNpcType=true) is never changed.
        internal const long WildlingSwordNpc = 2598229157892424643;   // npcRisenWildlingSwordA (shipped)
        internal const long WarrickBossNpc = 2680182020363611965;     // npcWarrickBoss, EnemyType Boss
        internal const long WarrickEnemyNpc = 670058593051072033;     // npcWarrickEnemy, EnemyType Giant, same AI
        internal const string DefaultMinionNpc = "native";
        internal const int DefaultMinionMaxActive = 1;

        // Runtime asset Path is empty in the release build (0.15.2 playtest), so defaults are GUIDs read offline from
        // qdb_assets_all: bestialPowerGestureData (no gesture is named roar; maintainer used this one) and the inner ring.
        internal const string DefaultRoarGesture = "2126111680215882670";   // bestialPowerGestureData
        internal const string DefaultRoarAction = "4386907888524794362";    // mutantSoldierAttackDelayedAOEData (Warrick's delayed-AOE move). The SwordAOEInner/Middle/Outer assets are the spawned cascades, not ActionData (0.15.12 playtest).
        internal const int RoarCooldownSeconds = 3;

        internal static bool IsWarrickNpc(long npc) => npc == WarrickBossNpc || npc == WarrickEnemyNpc;

        // Null denotes a keyword; zero denotes an invalid setting.
        internal static long? RoarAssetGuid(string setting)
        {
            if (string.IsNullOrWhiteSpace(setting)) return 0;
            return long.TryParse(setting, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture,
                out long guid) ? System.Math.Max(0, guid) : null;
        }

        internal static bool MatchesRoarAsset(string setting, long guid, string path) =>
            guid > 0 && (RoarAssetGuid(setting) is long expected ? guid == expected :
                path != null && path.IndexOf(setting.Trim(), System.StringComparison.OrdinalIgnoreCase) >= 0);

        // "native" -> 0 (keep shipped data); named presets; or a positive NpcData GUID. Anything else -> 0.
        internal static long MinionNpcGuid(string setting)
        {
            string s = (setting ?? "").Trim().ToLowerInvariant();
            switch (s)
            {
                case "warrick_boss": return WarrickBossNpc;
                case "warrick_enemy": return WarrickEnemyNpc;
                case "wildling": return WildlingSwordNpc;
                case "": case "native": return 0;
            }
            return long.TryParse(s, out long guid) && guid > 0 ? guid : 0;
        }

        // MaxActiveMinions to write on the raiseMinion asset: only while the summon is swapped and the setting is
        // positive (capped at the shipped 5); otherwise keep the shipped value.
        internal static int MinionMaxActive(long swapGuid, int setting, int shipped) =>
            swapGuid == 0 || setting <= 0 ? shipped : System.Math.Min(setting, System.Math.Max(shipped, 1));

        internal static string NpcName(long npc) => npc switch
        {
            WildlingSwordNpc => "npcRisenWildlingSwordA", WarrickBossNpc => "npcWarrickBoss", WarrickEnemyNpc => "npcWarrickEnemy",
            _ => npc.ToString(),
        };

        // 0.15.12 playtest: Warrick was stuck-teleported 10.9 m away while following. Within range a following minion is
        // now held too, but always for a bounded time (maxSeconds, or 10 s when maxSeconds is 0) and hits do not extend
        // it, so a minion blocked on its way back still returns. Off-follow keeps the hit extension and the 0 = unlimited.
        internal const int FollowingStuckHoldDefaultSeconds = 10;

        internal static float ClampBossFollowTeleportSeconds(float seconds) => System.Math.Clamp(seconds, 0f, 10f);

        internal static bool BossFollowStillExpired(double stillSeconds, double limitSeconds) =>
            limitSeconds > 0 && stillSeconds >= limitSeconds;

        // T-016 idle-follow. RaisedMinionSystem.Update only follows the owner while the minion has no attack target,
        // and IsTargetStillValid has no distance check, so a Boss that holds a target without acting on it stands
        // still while the owner walks off. Such a minion gets its targets rejected until it is back at the owner.
        internal const double BossIdleFollowMaxSeconds = 30, BossIdleHitGraceSeconds = 5;

        internal static float ClampBossIdleFollowSeconds(float seconds) => System.Math.Clamp(seconds, 0f, 30f);

        // T-036: the navmesh re-pick from T-016 applies to every raised minion. Raised corpses keep their own world-enemy
        // AI, which (like Warrick / Echo Knight) ships NavMeshDynamicSearch=false and never leaves its area in vanilla.
        // Boss-rune minions follow boss_minion_nav_dynamic_search, all others minion_nav_dynamic_search.
        internal static bool WantsNavDynamicSearch(bool bossRuneMinion, bool bossNavSetting, bool minionNavSetting) =>
            bossRuneMinion ? bossNavSetting : minionNavSetting;

        // An action in progress doubles the wait instead of vetoing it: a wind-up should not be cut short, but a Boss
        // that keeps an idle action on the layer must not be stuck forever either.
        internal static bool BossIdleShouldFollow(bool following, double ownerDist, double restDistance, double stillSeconds,
            double limitSeconds, bool actionBusy, long now, long? lastHit) =>
            limitSeconds > 0 && !following && ownerDist > restDistance + 1.0 &&
            stillSeconds >= (actionBusy ? limitSeconds * 2 : limitSeconds) &&
            (lastHit == null || now - lastHit.Value > (long)(BossIdleHitGraceSeconds * 65536));

        internal static string BossIdleFollowEnd(double ownerDist, double restDistance, bool hasFollowed, bool following,
            double elapsedSeconds, bool hitSinceStart) =>
            hitSinceStart ? "hit" : ownerDist <= restDistance ? "arrived" : hasFollowed && !following ? "stopped" :
            elapsedSeconds >= BossIdleFollowMaxSeconds ? "timeout" : null;

        // Hold range: horizontal distance within the teleport distance and |dy| within maxDy (maxDy <= 0 = no limit).
        internal static bool InHoldRange(double horiz, double dy, double maxDist, double maxDy) =>
            horiz <= maxDist && (maxDy <= 0 || System.Math.Abs(dy) <= maxDy);
        internal static bool ShouldHoldStuckTeleport(bool following, bool withinRange, bool near, long heldRaw, int maxSeconds,
            long nowRaw, long? lastHitRaw)
        {
            if (near) return true;
            if (!withinRange) return false;
            if (following) return heldRaw < ((long)(maxSeconds > 0 ? maxSeconds : FollowingStuckHoldDefaultSeconds) << 16);
            return maxSeconds == 0 || heldRaw < ((long)maxSeconds << 16) ||
                (lastHitRaw is long hit && hit <= nowRaw && nowRaw - hit <= (5L << 16));
        }

        // Unity/Quantum log form of an EntityRef: E.<index:5>.<version:3> (raw = flag bit 63 | version << 32 | index).
        internal static string EntityLabel(ulong raw) =>
            "E." + (raw & 0xFFFFFFFFUL).ToString("D5") + "." + ((raw >> 32) & 0x7FFFFFFFUL).ToString("D3");

        internal static double DistanceRaw(long ax, long ay, long az, long bx, long by, long bz)
        {
            double dx = (bx - ax) / 65536.0, dy = (by - ay) / 65536.0, dz = (bz - az) / 65536.0;
            return System.Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        // Native PayloadProxyGroup inside Damage inside EventDamageResolved: the proxy buffer (8-byte EntityRefs) must
        // fit inside the group, the group inside Damage, and the slot counter must sit before the buffer.
        internal static bool ProxyLayoutOk(int offDamage, int offProxy, int groupSize, int damageSize, int offSlots, int offSlotIndex, int slotCount) =>
            offDamage >= 16 && offProxy >= 0 && groupSize > 0 && offProxy + groupSize <= damageSize &&
            offSlots >= 0 && (offSlots & 7) == 0 && slotCount >= 1 && slotCount <= 32 && offSlots + slotCount * 8 <= groupSize &&
            offSlotIndex >= 0 && offSlotIndex + 4 <= offSlots;

        // FP raw values are 16.16 fixed point.
        internal static bool LifetimeExpired(long birthRaw, long nowRaw, int lifetimeSeconds) =>
            lifetimeSeconds > 0 && nowRaw >= birthRaw && nowRaw - birthRaw >= (long)lifetimeSeconds << 16;

        // Minion<->hero and minion<->minion are allies; hero<->hero is never changed (keeps player friendly fire).
        internal static bool BlocksRaisedMinionDamage(bool sourcePlayer, bool sourceRaisedByPlayer, bool hitPlayer, bool hitRaisedByPlayer)
            => sourceRaisedByPlayer && (hitPlayer || hitRaisedByPlayer) || sourcePlayer && hitRaisedByPlayer;

        internal static bool MinionPairIsAllied(bool aMinion, bool aHero, bool bMinion, bool bHero) =>
            (aMinion && (bHero || bMinion)) || (bMinion && (aHero || aMinion));

        internal static bool IsNecromancyRune(long rune) =>
            rune == RaiseMinionRune || rune == ReviveRune || rune == HealMinionsRune;

        internal static bool IsNecromancyTome(long itemData) => itemData == TomeOfHealing || itemData == CodexItemGuid;

        // Only the Tome of Healing and Necromancy Codex gain the three necromancy runes; every other pairing keeps the native result.
        internal static bool TomeAccepts(long itemData, long rune) => IsNecromancyTome(itemData) && IsNecromancyRune(rune);

        // WeaponClass.None == 0. The pointer overload cannot see the item GUID, so it relies on the tome's
        // empty class; staff/wand already accept these runes natively.
        internal static bool ClasslessAccepts(int weaponClass, long rune) => weaponClass == 0 && IsNecromancyRune(rune);

        // Native HeroRuneSlot is three QBoolean (int) + RuneDataRef (int). Write only when the interop layout
        // matches the native sizes and the slot array fits inside the component.
        internal static bool SlotLayoutOk(int slotSize, int managedSlot, int wcSize, int managedWc, int offSlots, int count,
            int offStatic, int offUnlocked, int offRune)
        {
            // managedWc is informational only: the interop struct models the fixed slot buffer as one byte,
            // so its managed size is smaller than native (seen in game: 12 vs 72). Offsets before the buffer still match.
            if (slotSize != 16 || managedSlot != slotSize || count <= 0) return false;
            if (offSlots < 0 || offSlots + count * slotSize > wcSize) return false;
            int[] offs = { offStatic, offUnlocked, offRune };
            foreach (int o in offs) if (o < 0 || o + 4 > slotSize || (o & 3) != 0) return false;
            return offStatic != offUnlocked && offStatic != offRune && offUnlocked != offRune;
        }

        // Grant a rune only into a known hero and only when the hero holds none of it anywhere.
        internal static bool ShouldGrant(bool requested, bool verified, bool heroValid, int ownedCount) =>
            requested && verified && heroValid && ownedCount == 0;

        // T-145: hot-path fast-return gates when the active Frame holds zero RaisedMinionComponent instances
        // (and for offline damage hooks, zero retired minion damage owners).
        internal const int MissingViewFallbackScanIntervalMs = 1500;

        internal static bool ShouldRunMinionFrameHook(int frameMinionCount, bool hasRetiredOfflineSources = false) =>
            frameMinionCount > 0 || hasRetiredOfflineSources;

        internal static bool ShouldInstallNavProbe(bool navDiagnosticsEnabled) => navDiagnosticsEnabled;
    }
}
