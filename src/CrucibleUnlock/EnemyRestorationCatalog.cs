using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrucibleUnlock
{
    public sealed class EnemyRestorationCatalog
    {
        public const long LocalGuidBase = 4000000000000000000L;
        public const long ActionRepairLocalGuidBase = LocalGuidBase + 200000L;
        public const string RepairModeConvertSpawnToProjectile = "convert_spawn_to_projectile";
        public const string RepairModeReplaceSpawnEntity = "replace_spawn_entity";
        public const int MaxActionProjectileEvents = 12;
        public const string ExpectedQdbHash = "c4d93c337d8e5d742d23cc3147b64de844be69bde3b0639a62535a4248960cea";
        [JsonPropertyName("schema_version")] public int SchemaVersion { get; set; }
        [JsonPropertyName("steam_build_id")] public string SteamBuildId { get; set; }
        [JsonPropertyName("source_qdb_sha256")] public string SourceQdbHash { get; set; }
        [JsonPropertyName("team_guid")] public long TeamGuid { get; set; }
        [JsonPropertyName("profiles")] public EnemyRestorationProfile[] Profiles { get; set; }
        [JsonIgnore] private Dictionary<long, long> _actionRepairSourceByClone;

        public bool TryGetActionRepairSourceGuid(long clonedActionGuid, out long sourceActionGuid)
        {
            if (_actionRepairSourceByClone != null && _actionRepairSourceByClone.TryGetValue(clonedActionGuid, out sourceActionGuid))
                return true;
            sourceActionGuid = 0;
            return false;
        }

        public static EnemyRestorationCatalog Load()
        {
            using Stream stream = typeof(EnemyRestorationCatalog).Assembly.GetManifestResourceStream("NRFW.EnemyRestoration.Bindings.json")
                ?? throw new InvalidOperationException("Embedded enemy bindings are missing.");
            var result = JsonSerializer.Deserialize<EnemyRestorationCatalog>(stream);
            if (result == null || result.SchemaVersion != 1 || result.SteamBuildId != "22928553" ||
                result.SourceQdbHash != ExpectedQdbHash || result.TeamGuid == 0 || result.Profiles == null || result.Profiles.Length == 0)
                throw new InvalidOperationException("Enemy restoration catalog/version is invalid.");
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var usedDynamicGuids = new HashSet<long>();
            var repairSourceByClone = new Dictionary<long, long>();
            int nextRepairIndex = 0;
            for (int i = 0; i < result.Profiles.Length; i++)
            {
                var p = result.Profiles[i];
                if (p == null || string.IsNullOrWhiteSpace(p.Key) || !keys.Add(p.Key) || p.NpcTemplateGuid <= 0 ||
                    p.HostTemplateGuid <= 0 || p.ControllerTemplateGuid <= 0 || p.ViewTemplateGuid <= 0 ||
                    (!p.IsGeneric && p.WeaponGuid <= 0) || p.PrefabGuid == null)
                    throw new InvalidOperationException("Enemy restoration profile is invalid or duplicated.");
                p.Index = i;
                p.TeamGuid = result.TeamGuid;
                p.BlockedActions ??= Array.Empty<long>();
                p.UnmutedActions ??= Array.Empty<long>();
                p.ActionRepairs ??= Array.Empty<EnemyActionRepair>();
                if (p.IsGeneric && (p.WeaponGuid != 0 || p.OffhandGuid != 0 || p.HasPrivateWeapon || p.CostumeSourceViewGuid != 0 || p.CombatSpacing != null))
                    throw new InvalidOperationException("Generic enemy profile cannot configure weapons, costume override, or humanoid spacing: " + p.Key);
                if (p.UsesOffhandPrivateWeapon && p.OffhandGuid <= 0)
                    throw new InvalidOperationException("Offhand private weapon requires OffhandGuid: " + p.Key);
                if (!usedDynamicGuids.Add(p.HostGuid) || !usedDynamicGuids.Add(p.ControllerGuid) ||
                    !usedDynamicGuids.Add(p.ViewGuid) || !usedDynamicGuids.Add(p.NpcGuid) ||
                    (p.HasPrivateWeapon && !usedDynamicGuids.Add(p.PrivateWeaponGuid)))
                    throw new InvalidOperationException("Duplicate dynamic enemy asset GUID in profile: " + p.Key);
                if (p.AdditionalAffixes != null)
                    for (int a = 0; a < p.AdditionalAffixes.Length; a++)
                        if (p.AdditionalAffixes[a] <= 0)
                            throw new InvalidOperationException("Invalid affix GUID in profile: " + p.Key);
                var blockedSet = new HashSet<long>();
                for (int b = 0; b < p.BlockedActions.Length; b++)
                    if (p.BlockedActions[b] <= 0 || !blockedSet.Add(p.BlockedActions[b]))
                        throw new InvalidOperationException("Invalid or duplicate blocked action GUID in profile: " + p.Key);
                var unmutedSet = new HashSet<long>();
                for (int u = 0; u < p.UnmutedActions.Length; u++)
                {
                    long guid = p.UnmutedActions[u];
                    if (guid <= 0 || !unmutedSet.Add(guid) || blockedSet.Contains(guid))
                        throw new InvalidOperationException("Invalid, duplicate, or blocked unmuted action GUID in profile: " + p.Key);
                }
                var repairSources = new HashSet<long>();
                for (int r = 0; r < p.ActionRepairs.Length; r++)
                {
                    var repair = p.ActionRepairs[r];
                    if (repair == null || repair.SourceActionGuid <= 0 || repair.TargetGuid <= 0 ||
                        blockedSet.Contains(repair.SourceActionGuid) || !repairSources.Add(repair.SourceActionGuid))
                        throw new InvalidOperationException("Invalid or conflicting action repair in profile: " + p.Key);
                    if (string.Equals(repair.Mode, RepairModeConvertSpawnToProjectile, StringComparison.Ordinal))
                    {
                        if (repair.Projectiles == null || repair.Projectiles.Length == 0 || repair.Projectiles.Length > MaxActionProjectileEvents)
                            throw new InvalidOperationException("Projectile action repair must declare 1..12 projectiles: " + p.Key);
                        if (repair.LocalPosOverride != null || repair.LocalRotOverride != null)
                            throw new InvalidOperationException("Projectile action repair cannot set spawn entity overrides: " + p.Key);
                        for (int k = 0; k < repair.Projectiles.Length; k++)
                        {
                            var spec = repair.Projectiles[k];
                            if (spec == null || double.IsNaN(spec.SpawnTime) || double.IsNaN(spec.ReleaseTime) ||
                                spec.SpawnTime < 0 || spec.ReleaseTime < spec.SpawnTime ||
                                spec.LocalPos == null || spec.LocalPos.Length != 3)
                                throw new InvalidOperationException("Invalid projectile event spec in profile: " + p.Key);
                        }
                    }
                    else if (string.Equals(repair.Mode, RepairModeReplaceSpawnEntity, StringComparison.Ordinal))
                    {
                        if (repair.Projectiles != null && repair.Projectiles.Length > 0)
                            throw new InvalidOperationException("Spawn-entity repair cannot declare projectiles: " + p.Key);
                        if (repair.LocalPosOverride != null && repair.LocalPosOverride.Length != 3)
                            throw new InvalidOperationException("Invalid local_pos_override length in profile: " + p.Key);
                        if (repair.LocalRotOverride != null && repair.LocalRotOverride.Length != 4)
                            throw new InvalidOperationException("Invalid local_rot_override length in profile: " + p.Key);
                    }
                    else
                    {
                        throw new InvalidOperationException("Unsupported action repair mode '" + repair.Mode + "' in profile: " + p.Key);
                    }
                    repair.RepairIndex = nextRepairIndex++;
                    repair.ClonedActionGuid = DynamicGuid(checked(ActionRepairLocalGuidBase + repair.RepairIndex));
                    if (!usedDynamicGuids.Add(repair.ClonedActionGuid))
                        throw new InvalidOperationException("Duplicate cloned action GUID in profile: " + p.Key);
                    repairSourceByClone.Add(repair.ClonedActionGuid, repair.SourceActionGuid);
                }
                if (p.CombatSpacing != null)
                {
                    var s = p.CombatSpacing;
                    if (s.UnlockActionsFromSlot < 0 || s.UnlockActionsFromSlot > 2 ||
                        s.StrafeDistanceMin < 0 || s.StrafeDistanceOpt < s.StrafeDistanceMin ||
                        s.StrafeDistanceMax < s.StrafeDistanceOpt || s.BackAwaySpeed <= 0)
                        throw new InvalidOperationException("Invalid combat_spacing configuration in profile: " + p.Key);
                }
            }
            result._actionRepairSourceByClone = repairSourceByClone;
            return result;
        }

        // Verified from the shipped AssetGuid(Int64, AssetGuidType) constructor:
        // the top two bits hold the type. DynamicExplicit=3; do not reuse static IDs.
        public static long DynamicGuid(long localGuid)
        {
            if (localGuid < 0 || (ulong)localGuid >= (1UL << 62)) throw new ArgumentOutOfRangeException(nameof(localGuid));
            return unchecked((long)((ulong)localGuid | 0xC000000000000000UL));
        }
    }

    public sealed class EnemyRestorationProfile
    {
        [JsonPropertyName("key")] public string Key { get; set; }
        [JsonPropertyName("label")] public string Label { get; set; }
        [JsonPropertyName("is_generic")] public bool IsGeneric { get; set; }
        [JsonPropertyName("npc_template_guid")] public long NpcTemplateGuid { get; set; }
        [JsonPropertyName("host_template_guid")] public long HostTemplateGuid { get; set; }
        [JsonPropertyName("controller_template_guid")] public long ControllerTemplateGuid { get; set; }
        [JsonPropertyName("weapon_guid")] public long WeaponGuid { get; set; }
        [JsonPropertyName("offhand_guid")] public long OffhandGuid { get; set; }
        [JsonPropertyName("character_type")] public int CharacterType { get; set; }
        [JsonPropertyName("enemy_faction")] public int EnemyFaction { get; set; }
        [JsonPropertyName("combat_style")] public int CombatStyle { get; set; }
        [JsonPropertyName("additional_affixes")] public long[] AdditionalAffixes { get; set; }
        [JsonPropertyName("blocked_actions")] public long[] BlockedActions { get; set; }
        [JsonPropertyName("unmuted_actions")] public long[] UnmutedActions { get; set; }
        [JsonPropertyName("action_repairs")] public EnemyActionRepair[] ActionRepairs { get; set; }
        [JsonPropertyName("combat_spacing")] public EnemyCombatSpacing CombatSpacing { get; set; }
        [JsonPropertyName("private_weapon_slot")] public string PrivateWeaponSlot { get; set; }
        [JsonPropertyName("parried_hit_reaction_guid")] public long ParriedHitReactionGuid { get; set; }
        [JsonPropertyName("recoil_reaction_guid")] public long RecoilReactionGuid { get; set; }
        [JsonPropertyName("view_template_guid")] public long ViewTemplateGuid { get; set; }
        [JsonPropertyName("costume_source_view_guid")] public long CostumeSourceViewGuid { get; set; }
        [JsonPropertyName("prefab_guid")] public EnemyRestorationPrefabGuid PrefabGuid { get; set; }
        [JsonPropertyName("prefab_name")] public string PrefabName { get; set; }
        [JsonIgnore] public int Index { get; set; }
        [JsonIgnore] public long TeamGuid { get; set; }
        public long Id(int offset) => EnemyRestorationCatalog.DynamicGuid(checked(EnemyRestorationCatalog.LocalGuidBase + Index * 10L + offset));
        [JsonIgnore] public long HostGuid => Id(0);
        [JsonIgnore] public long ControllerGuid => Id(1);
        [JsonIgnore] public long ViewGuid => Id(2);
        [JsonIgnore] public long NpcGuid => Id(3);
        [JsonIgnore] public long PrivateWeaponGuid => Id(4);
        [JsonIgnore] public bool UsesOffhandPrivateWeapon => string.Equals(PrivateWeaponSlot, "offhand", StringComparison.Ordinal);
        [JsonIgnore] public bool HasPrivateWeapon => (BlockedActions != null && BlockedActions.Length > 0) ||
            (UnmutedActions != null && UnmutedActions.Length > 0) ||
            (ActionRepairs != null && ActionRepairs.Length > 0) ||
            ParriedHitReactionGuid > 0 || RecoilReactionGuid > 0;
        [JsonIgnore] public long PrivateWeaponSourceGuid => UsesOffhandPrivateWeapon ? OffhandGuid : WeaponGuid;
        [JsonIgnore] public long EffectiveMainWeaponGuid => HasPrivateWeapon && !UsesOffhandPrivateWeapon ? PrivateWeaponGuid : WeaponGuid;
        [JsonIgnore] public long EffectiveOffhandWeaponGuid => HasPrivateWeapon && UsesOffhandPrivateWeapon ? PrivateWeaponGuid : OffhandGuid;
        public string Path(string role) => "enemy-restoration/" + Key + "/" + role;
    }

    public sealed class EnemyActionProjectileSpec
    {
        [JsonPropertyName("spawn_time")] public double SpawnTime { get; set; }
        [JsonPropertyName("release_time")] public double ReleaseTime { get; set; }
        [JsonPropertyName("local_pos")] public double[] LocalPos { get; set; }
    }

    public sealed class EnemyActionRepair
    {
        [JsonPropertyName("source_action_guid")] public long SourceActionGuid { get; set; }
        [JsonPropertyName("source_action_name")] public string SourceActionName { get; set; }
        [JsonPropertyName("mode")] public string Mode { get; set; }
        [JsonPropertyName("replaced_missing_guid")] public long ReplacedMissingGuid { get; set; }
        [JsonPropertyName("target_guid")] public long TargetGuid { get; set; }
        [JsonPropertyName("target_name")] public string TargetName { get; set; }
        [JsonPropertyName("target_group")] public int TargetGroup { get; set; }
        [JsonPropertyName("target_mode")] public int TargetMode { get; set; }
        [JsonPropertyName("charge")] public double Charge { get; set; }
        [JsonPropertyName("direction_enabled")] public bool DirectionEnabled { get; set; }
        [JsonPropertyName("direction_include_movement")] public bool DirectionIncludeMovement { get; set; }
        [JsonPropertyName("direction_target_move_speed_max")] public double DirectionTargetMoveSpeedMax { get; set; }
        [JsonPropertyName("direction_horizontal_angle_max")] public double DirectionHorizontalAngleMax { get; set; }
        [JsonPropertyName("direction_horizontal_angle_offset")] public double DirectionHorizontalAngleOffset { get; set; }
        [JsonPropertyName("direction_target_snap_cone_angle")] public double DirectionTargetSnapConeAngle { get; set; }
        [JsonPropertyName("direction_disable_homing")] public bool DirectionDisableHoming { get; set; }
        [JsonPropertyName("projectiles")] public EnemyActionProjectileSpec[] Projectiles { get; set; }
        [JsonPropertyName("local_pos_override")] public double[] LocalPosOverride { get; set; }
        [JsonPropertyName("local_rot_override")] public double[] LocalRotOverride { get; set; }
        [JsonIgnore] public int RepairIndex { get; set; }
        [JsonIgnore] public long ClonedActionGuid { get; set; }
    }

    public sealed class EnemyCombatSpacing
    {
        [JsonPropertyName("unlock_actions_from_slot")] public int UnlockActionsFromSlot { get; set; }
        [JsonPropertyName("enable_strafe")] public bool EnableStrafe { get; set; }
        [JsonPropertyName("strafe_distance_min")] public double StrafeDistanceMin { get; set; }
        [JsonPropertyName("strafe_distance_opt")] public double StrafeDistanceOpt { get; set; }
        [JsonPropertyName("strafe_distance_max")] public double StrafeDistanceMax { get; set; }
        [JsonPropertyName("back_away_speed")] public double BackAwaySpeed { get; set; }
        [JsonPropertyName("enable_chase")] public bool EnableChase { get; set; }
    }

    public sealed class EnemyRestorationPrefabGuid
    {
        [JsonPropertyName("m_data1")] public ulong Data1 { get; set; }
        [JsonPropertyName("m_data2")] public ulong Data2 { get; set; }
    }
}
