using CrucibleUnlock;

int checks = 0;
void Check(bool ok, string detail) { checks++; if (!ok) throw new Exception(detail); }
var catalog = EnemyRestorationCatalog.Load();
Check(catalog.Profiles.Length == 14, "embedded catalog must supply all approved enemies");
Check(EnemyRestorationCatalog.DynamicGuid(0) == -4611686018427387904L, "explicit dynamic GUID tag");
Check(EnemyRestorationCatalog.DynamicGuid(4000000000000000000L) == -611686018427387904L, "large local ID conversion");
Check(EnemyRestorationRegistration.KeepAction(6, new long[] {7}, new long[] {11}), "good combo retained");
Check(!EnemyRestorationRegistration.KeepAction(11, Array.Empty<long>(), new long[] {11}), "bad primary removed");
Check(!EnemyRestorationRegistration.KeepAction(6, new long[] {11}, new long[] {11}), "bad required combo removes entry");
Check(EnemyRestorationRegistration.ToFpRaw(0.0) == 0L && EnemyRestorationRegistration.ToFpRaw(1.0) == 65536L &&
      EnemyRestorationRegistration.ToFpRaw(-1.0) == -65536L && EnemyRestorationRegistration.ToFpRaw(3.0) == 196608L &&
      EnemyRestorationRegistration.ToFpRaw(0.5) == 32768L, "FP raw conversion matches Q16.16 fixed point");
var backend = new MemoryBackend();
var definitions = EnemyRestorationRegistration.Register(catalog, backend);
Check(definitions.Count == 69, "all roles really registered, including eight private weapons and five repaired actions");
Check(definitions.Count(d => d.Role == EnemyAssetRole.Action) == 5, "five repaired actions registered");
int lastActionIdx = definitions.FindLastIndex(d => d.Role == EnemyAssetRole.Action);
int firstWeaponIdx = definitions.FindIndex(d => d.Role == EnemyAssetRole.Weapon);
Check(lastActionIdx >= 0 && firstWeaponIdx > lastActionIdx, "repaired actions register before private weapons");
Check(catalog.Profiles.Count(p => p.HasPrivateWeapon) == 8, "eight profiles require private weapons");
var allDynamicGuids = new HashSet<long>
{
    EnemyRestorationCatalog.DynamicGuid(EnemyRestorationCatalog.LocalGuidBase + 100000L), // ThirdTrialPolicy.PlaylistGuid
    EnemyRestorationCatalog.DynamicGuid(EnemyRestorationCatalog.LocalGuidBase + 100001L), // FourthTrialPolicy.PrivatePlaylistGuid
};
foreach (var p in catalog.Profiles) {
    Check(allDynamicGuids.Add(p.HostGuid) && allDynamicGuids.Add(p.ControllerGuid) && allDynamicGuids.Add(p.ViewGuid) && allDynamicGuids.Add(p.NpcGuid),
        "unique dynamic profile GUIDs " + p.Key);
    if (p.HasPrivateWeapon) Check(allDynamicGuids.Add(p.PrivateWeaponGuid), "unique private weapon GUID " + p.Key);
    foreach (var r in p.ActionRepairs) {
        Check(r.ClonedActionGuid < 0 && allDynamicGuids.Add(r.ClonedActionGuid), "unique negative dynamic cloned action GUID " + r.SourceActionName);
        Check(catalog.TryGetActionRepairSourceGuid(r.ClonedActionGuid, out long mappedSource) && mappedSource == r.SourceActionGuid,
            "ActionView bridge maps cloned action GUID back to original " + r.SourceActionName);
        Check(backend.Assets[r.ClonedActionGuid].SourceGuid == r.SourceActionGuid, "cloned action registers from source " + r.SourceActionName);
    }
    var npc = backend.Assets[p.NpcGuid];
    Check(npc.Refs["host"] == p.HostGuid && npc.Refs["controller"] == p.ControllerGuid && npc.Refs["view"] == p.ViewGuid, "NPC connections " + p.Key);
    Check(backend.Assets[p.HostGuid].Refs["view"] == p.ViewGuid, "host view " + p.Key);
    Check(backend.Assets[p.ControllerGuid].Refs["weapon"] == p.EffectiveMainWeaponGuid, "original/private main weapon " + p.Key);
    Check(backend.Assets[p.ControllerGuid].Refs["offhand"] == p.EffectiveOffhandWeaponGuid, "original/private offhand " + p.Key);
}
Check(!catalog.TryGetActionRepairSourceGuid(42L, out _), "unknown static GUID not bridged");
Check(!catalog.TryGetActionRepairSourceGuid(EnemyRestorationCatalog.DynamicGuid(EnemyRestorationCatalog.LocalGuidBase + 999999L), out _), "unknown dynamic GUID not bridged");
Check(catalog.Profiles.All(p => p.AdditionalAffixes == null || !p.AdditionalAffixes.Contains(1088964236333637769L)), "no profile carries FactionRisen");
Check(!catalog.Profiles[9].AdditionalAffixes.Contains(1369230947554964141L), "dead tide bruiser has no fire infusion");
Check(catalog.Profiles[5].Key == "inquisitor_double_daggers" && catalog.Profiles[5].WeaponGuid == 1552071003108639402L, "profile 5 is inquisitor double daggers");
Check(catalog.Profiles[0].ParriedHitReactionGuid == 2167118018878239289L && catalog.Profiles[0].RecoilReactionGuid == 2092594356886952694L, "halberd has parry/recoil reactions");
Check(catalog.Profiles[5].ParriedHitReactionGuid == 2122162585542657617L && catalog.Profiles[5].RecoilReactionGuid == 1496781608746759672L, "double daggers has parry/recoil reactions");
Check(catalog.Profiles[8].WeaponGuid == 4385191011019394010L && catalog.Profiles[8].OffhandGuid == 2933674342037871266L && catalog.Profiles[8].UsesOffhandPrivateWeapon && catalog.Profiles[8].CombatStyle == 2, "crossbow uses knife mainhand and pruned crossbow offhand");
Check(catalog.Profiles[3].EnemyFaction == 32768 && catalog.Profiles[4].EnemyFaction == 32768, "keepers use enemy faction");
Check(catalog.Profiles[0].CostumeSourceViewGuid == 1179561040136451724L && catalog.Profiles[1].CostumeSourceViewGuid == 3921529471912811674L && catalog.Profiles[5].CostumeSourceViewGuid == 1179561040136451724L && catalog.Profiles[7].CostumeSourceViewGuid == 2296993486721618178L, "expected costume source views configured");
Check(EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids.Length == 12 && new HashSet<long>(EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids).Count == 12 && EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids.All(g => g > 0), "T-041 all 12 double-dagger action GUIDs distinct and non-zero");
foreach (long g in EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids) {
    Check(EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(g, -65536L, 0), "double dagger action requires -100% damage/school=0 repair: " + g);
    Check(EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(g, -65536L, 9), "double dagger action with -100% damage still requires repair: " + g);
    Check(!EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(g, 0L, 9), "repaired double dagger action does not re-repair: " + g);
}
Check(!EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(1355227966272691741L, -65536L, 0), "shared enemyKnifeBackAttackData must never be globally mutated");
Check(!EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(4425359972549590176L, -65536L, 0), "shared enemyRapierAttackAData must never be globally mutated");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(1270755729702382302L, out long pKnife) && pKnife == 2122162585542657617L, "knife parry maps to SwordParryReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(4012230656336904338L, out long pRapier) && pRapier == 2122162585542657617L, "rapier parry maps to SwordParryReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(2167118018878239289L, out long pHalberd) && pHalberd == 2122162585542657617L, "halberd parry maps to SwordParryReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(3097876857612476600L, out long bKnife) && bKnife == 1496781608746759672L, "knife blocked maps to SwordBlockedReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(3179814013655028468L, out long bRapier) && bRapier == 1496781608746759672L, "rapier blocked maps to SwordBlockedReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(2092594356886952694L, out long bHalberd) && bHalberd == 1496781608746759672L, "halberd blocked maps to SwordBlockedReactionGuid");
Check(!EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(42L, out _), "unrelated action does not resolve reaction template");
var staff = catalog.Profiles[10];
Check(staff.Key == "inquisitor_staff" && staff.CostumeSourceViewGuid == 1179561040136451724L && staff.CombatStyle == 2 && !staff.IsGeneric, "T-040 inquisitor_staff configured");
Check(staff.BlockedActions.Length == 0 && staff.HasPrivateWeapon, "T-077 inquisitor_staff leaves zero blocked actions while retaining private weapon");
Check(staff.UnmutedActions.Length == 1 && staff.UnmutedActions[0] == 1869440178793326423L, "T-077 inquisitor_staff unmutes 4-hit Multi Hit combo");
Check(EnemyRestorationRegistration.ShouldUnmuteAction(1869440178793326423L, staff.UnmutedActions) &&
      !EnemyRestorationRegistration.ShouldUnmuteAction(4536215528725459578L, staff.UnmutedActions), "ShouldUnmuteAction pure policy");
Check(staff.ActionRepairs.Length == 5, "T-077 inquisitor_staff repairs all 5 spell actions");
var staffRepairsBySrc = staff.ActionRepairs.ToDictionary(r => r.SourceActionGuid);
Check(staffRepairsBySrc[3356984145834573191L].Mode == EnemyRestorationCatalog.RepairModeConvertSpawnToProjectile &&
      staffRepairsBySrc[3356984145834573191L].TargetGuid == 2264231442976667368L &&
      staffRepairsBySrc[3356984145834573191L].Projectiles.Length == 1, "Magic Projectile repair configured");
Check(staffRepairsBySrc[1980494871944493826L].Mode == EnemyRestorationCatalog.RepairModeConvertSpawnToProjectile &&
      staffRepairsBySrc[1980494871944493826L].TargetGuid == 2264231442976667368L &&
      staffRepairsBySrc[1980494871944493826L].Projectiles.Length == 5, "Multiple Fire Balls 5x repair configured");
Check(staffRepairsBySrc[276077059702575896L].Mode == EnemyRestorationCatalog.RepairModeReplaceSpawnEntity &&
      staffRepairsBySrc[276077059702575896L].TargetGuid == 2891859845749015254L &&
      staffRepairsBySrc[276077059702575896L].LocalPosOverride.SequenceEqual(new[] { 0.0, 0.0, 2.0 }) &&
      staffRepairsBySrc[276077059702575896L].LocalRotOverride.SequenceEqual(new[] { 0.0, 0.0, 0.0, 1.0 }), "Backstab Protection slam repair configured");
Check(staffRepairsBySrc[1551878732143769872L].Mode == EnemyRestorationCatalog.RepairModeReplaceSpawnEntity &&
      staffRepairsBySrc[1551878732143769872L].TargetGuid == 1731200086129670444L, "Magic Boom AOE repair configured");
Check(staffRepairsBySrc[231513580776679527L].Mode == EnemyRestorationCatalog.RepairModeReplaceSpawnEntity &&
      staffRepairsBySrc[231513580776679527L].TargetGuid == 938345782660645469L, "Magic AOE big burst repair configured");
Check(EnemyRestorationRegistration.RemapActionGuid(3356984145834573191L, staff.ActionRepairs) == staffRepairsBySrc[3356984145834573191L].ClonedActionGuid &&
      EnemyRestorationRegistration.RemapActionGuid(4536215528725459578L, staff.ActionRepairs) == 4536215528725459578L, "RemapActionGuid pure weapon rewiring policy");
Check(staff.CombatSpacing != null && staff.CombatSpacing.UnlockActionsFromSlot == 1 && staff.CombatSpacing.EnableStrafe &&
      staff.CombatSpacing.StrafeDistanceMin == 3.0 && staff.CombatSpacing.StrafeDistanceOpt == 6.0 &&
      staff.CombatSpacing.StrafeDistanceMax == 9.0 && staff.CombatSpacing.BackAwaySpeed == 3.0 && !staff.CombatSpacing.EnableChase,
      "T-077 inquisitor_staff caster combat_spacing configured");
Check(catalog.Profiles[11].Key == "duelist_rapier" && catalog.Profiles[11].ViewTemplateGuid == 2068748903748226794L && catalog.Profiles[11].CharacterType == 21 && !catalog.Profiles[11].IsGeneric, "T-040 duelist_rapier configured");
Check(catalog.Profiles[12].Key == "cave_greathammer" && catalog.Profiles[12].ViewTemplateGuid == 2052555454811022408L && catalog.Profiles[12].CharacterType == 21 && !catalog.Profiles[12].IsGeneric, "T-040 cave_greathammer configured");
Check(catalog.Profiles[13].Key == "brute_female" && catalog.Profiles[13].IsGeneric && catalog.Profiles[13].WeaponGuid == 0 && catalog.Profiles[13].CharacterType == 17 && !catalog.Profiles[13].HasPrivateWeapon, "T-040 brute_female generic profile configured");
Check(!catalog.Profiles[13].AdditionalAffixes.Contains(4414630792612860875L), "brute_female omits PrisonnerBruteBoss affix");
int originalCount = backend.RegisterCalls;
EnemyRestorationRegistration.Register(catalog, backend);
Check(backend.RegisterCalls == originalCount, "initialization repeated without replacing assets");
var collision = new MemoryBackend();
collision.Assets[catalog.Profiles[0].HostGuid] = new Token { Path = "another-mod" };
try { EnemyRestorationRegistration.Register(catalog, collision); throw new Exception("collision accepted"); }
catch (InvalidOperationException) { Check(collision.RegisterCalls == 0, "collision prevented all writes"); }
var fault = new MemoryBackend { FailAfterInsert = 7 };
try { EnemyRestorationRegistration.Register(catalog, fault); throw new Exception("failure swallowed"); }
catch (InvalidOperationException) { Check(fault.Assets.Count == 0, "rollback includes partially registered throwing asset"); }
var incomplete = new MemoryBackend();
EnemyRestorationRegistration.Register(catalog, incomplete);
incomplete.Assets.Remove(catalog.Profiles[0].NpcGuid);
int priorWrites = incomplete.RegisterCalls;
try { EnemyRestorationRegistration.Register(catalog, incomplete); throw new Exception("partial graph accepted"); }
catch (InvalidOperationException) { Check(incomplete.RegisterCalls == priorWrites && incomplete.Assets.Count == 68, "partial existing graph is left intact, with no repair writes"); }
var prepareFailure = new MemoryBackend { FailClone = 4 };
try { EnemyRestorationRegistration.Register(catalog, prepareFailure); throw new Exception("clone failure swallowed"); }
catch (InvalidOperationException) { Check(prepareFailure.RegisterCalls == 0 && prepareFailure.Assets.Count == 0, "all graph preparation completes before the first write"); }
Check(backend.Assets[catalog.Profiles[0].NpcGuid].SourceGuid == 1084336240379028843L, "NPC clone uses the actual halberd combat donor");
Console.WriteLine($"PASS: {checks} enemy runtime registration checks; no game assemblies loaded.");

sealed class Token {
    public string Path;
    public Dictionary<string,long> Refs = new();
    public long SourceGuid;
}
sealed class MemoryBackend : IEnemyRestorationBackend {
    public Dictionary<long,Token> Assets = new();
    public int RegisterCalls, FailAfterInsert, FailClone, CloneCalls;
    public object Find(long guid) => Assets.TryGetValue(guid, out var t) ? t : null;
    public object Clone(long sourceGuid, EnemyAssetRole role) {
        if (++CloneCalls == FailClone) throw new InvalidOperationException("injected clone failure");
        return new Token { SourceGuid=sourceGuid };
    }
    public object CreateView() => new Token();
    public void Configure(object obj, EnemyAssetDefinition def) {
        var t=(Token)obj;
        t.Path=def.Path;
        var p=def.Profile;
        if(def.Role==EnemyAssetRole.Host) t.Refs["view"]=p.ViewGuid;
        if(def.Role==EnemyAssetRole.Controller) {
            t.Refs["weapon"]=p.EffectiveMainWeaponGuid;
            t.Refs["offhand"]=p.EffectiveOffhandWeaponGuid;
        }
        if(def.Role==EnemyAssetRole.Npc) {
            t.Refs["host"]=p.HostGuid;t.Refs["controller"]=p.ControllerGuid;t.Refs["view"]=p.ViewGuid;
        }
    }
    public bool Matches(object obj, EnemyAssetDefinition def) => ((Token)obj).Path == def.Path;
    public void Register(object obj, EnemyAssetDefinition def) {
        Assets.Add(def.Guid,(Token)obj);
        if(++RegisterCalls==FailAfterInsert) throw new InvalidOperationException("injected post-insert failure");
    }
    public void Remove(EnemyAssetDefinition def) { Assets.Remove(def.Guid); }
}
