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
var backend = new MemoryBackend();
var definitions = EnemyRestorationRegistration.Register(catalog, backend);
Check(definitions.Count == 64, "all roles really registered, including eight private weapons");
Check(catalog.Profiles.Count(p => p.HasPrivateWeapon) == 8, "eight profiles require private weapons");
foreach (var p in catalog.Profiles) {
    var npc = backend.Assets[p.NpcGuid];
    Check(npc.Refs["host"] == p.HostGuid && npc.Refs["controller"] == p.ControllerGuid && npc.Refs["view"] == p.ViewGuid, "NPC connections " + p.Key);
    Check(backend.Assets[p.HostGuid].Refs["view"] == p.ViewGuid, "host view " + p.Key);
    Check(backend.Assets[p.ControllerGuid].Refs["weapon"] == p.EffectiveMainWeaponGuid, "original/private main weapon " + p.Key);
    Check(backend.Assets[p.ControllerGuid].Refs["offhand"] == p.EffectiveOffhandWeaponGuid, "original/private offhand " + p.Key);
}
Check(catalog.Profiles.All(p => p.AdditionalAffixes == null || !p.AdditionalAffixes.Contains(1088964236333637769L)), "no profile carries FactionRisen");
Check(!catalog.Profiles[9].AdditionalAffixes.Contains(1369230947554964141L), "dead tide bruiser has no fire infusion");
Check(catalog.Profiles[5].Key == "inquisitor_double_daggers" && catalog.Profiles[5].WeaponGuid == 1552071003108639402L, "profile 5 is inquisitor double daggers");
Check(catalog.Profiles[0].ParriedHitReactionGuid == 2167118018878239289L && catalog.Profiles[0].RecoilReactionGuid == 2092594356886952694L, "halberd has parry/recoil reactions");
Check(catalog.Profiles[5].ParriedHitReactionGuid == 2122162585542657617L && catalog.Profiles[5].RecoilReactionGuid == 1496781608746759672L, "double daggers has parry/recoil reactions");
Check(catalog.Profiles[8].WeaponGuid == 4385191011019394010L && catalog.Profiles[8].OffhandGuid == 2933674342037871266L && catalog.Profiles[8].UsesOffhandPrivateWeapon && catalog.Profiles[8].CombatStyle == 2, "crossbow uses knife mainhand and pruned crossbow offhand");
Check(catalog.Profiles[3].EnemyFaction == 32768 && catalog.Profiles[4].EnemyFaction == 32768, "keepers use enemy faction");
Check(catalog.Profiles[0].CostumeSourceViewGuid == 1179561040136451724L && catalog.Profiles[1].CostumeSourceViewGuid == 3921529471912811674L && catalog.Profiles[5].CostumeSourceViewGuid == 1179561040136451724L && catalog.Profiles[7].CostumeSourceViewGuid == 2296993486721618178L, "expected costume source views configured");
Check(catalog.Profiles[10].Key == "inquisitor_staff" && catalog.Profiles[10].ControllerTemplateGuid == 1879094964923569590L && catalog.Profiles[10].CostumeSourceViewGuid == 1179561040136451724L && catalog.Profiles[10].CombatStyle == 2 && !catalog.Profiles[10].IsGeneric, "T-040/T-041 inquisitor_staff configured with ranged controller");
Check(EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids.Length == 12 && new HashSet<long>(EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids).Count == 12 && EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids.All(g => g > 0), "T-041 all 12 double-dagger action GUIDs distinct and non-zero");
Check(EnemyRestorationActionRepairPolicy.StaffActionGuids.Length == 10 && new HashSet<long>(EnemyRestorationActionRepairPolicy.StaffActionGuids).Count == 10 && EnemyRestorationActionRepairPolicy.StaffActionGuids.All(g => g > 0), "T-041 all 10 staff action GUIDs distinct and non-zero");
foreach (long g in EnemyRestorationActionRepairPolicy.DoubleDaggerActionGuids) {
    Check(EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(g, -65536L, 0), "double dagger action requires -100% damage/school=0 repair: " + g);
    Check(EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(g, -65536L, 9), "double dagger action with -100% damage still requires repair: " + g);
    Check(!EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(g, 0L, 9), "repaired double dagger action does not re-repair: " + g);
}
Check(!EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(1355227966272691741L, -65536L, 0), "shared enemyKnifeBackAttackData must never be globally mutated");
Check(!EnemyRestorationActionRepairPolicy.NeedsZeroDamageRepair(4425359972549590176L, -65536L, 0), "shared enemyRapierAttackAData must never be globally mutated");
Check(EnemyRestorationActionRepairPolicy.TryMapStaffSpawnEntity(1517195206467649175L, out long repProj) && repProj == 2264231442976667368L, "deleted staff projectile entity maps to fireballMageGirlProjectileData");
Check(EnemyRestorationActionRepairPolicy.TryMapStaffSpawnEntity(1216095536748647184L, out long repBoom) && repBoom == 4378538294066780787L, "deleted staff boom entity maps to fireBurstCascadeData");
Check(EnemyRestorationActionRepairPolicy.TryMapStaffSpawnEntity(3691129084533141998L, out long repAoe) && repAoe == 2396034504303850539L, "deleted staff AOE entity maps to inquisitorFireDamageOverTimeCascadeData");
Check(!EnemyRestorationActionRepairPolicy.TryMapStaffSpawnEntity(2264231442976667368L, out _), "live replacement entity does not remap again");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(1270755729702382302L, out long pKnife) && pKnife == 2122162585542657617L, "knife parry maps to SwordParryReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(4012230656336904338L, out long pRapier) && pRapier == 2122162585542657617L, "rapier parry maps to SwordParryReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(2167118018878239289L, out long pHalberd) && pHalberd == 2122162585542657617L, "halberd parry maps to SwordParryReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(3097876857612476600L, out long bKnife) && bKnife == 1496781608746759672L, "knife blocked maps to SwordBlockedReactionGuid");
Check(EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(3179814013655028468L, out long bRapier) && bRapier == 1496781608746759672L, "rapier blocked maps to SwordBlockedReactionGuid");
Check(!EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate(42L, out _), "unrelated action does not resolve reaction template");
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
catch (InvalidOperationException) { Check(incomplete.RegisterCalls == priorWrites && incomplete.Assets.Count == 63, "partial existing graph is left intact, with no repair writes"); }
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
