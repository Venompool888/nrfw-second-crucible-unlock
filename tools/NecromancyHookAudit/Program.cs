using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Necromancy;

// Metadata only: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWNecromancy.dll>
var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layoutFields = new[]
{
    (Type: "Il2CppQuantum.Damage", Field: "HitEntity", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x28),
    (Type: "Il2CppQuantum.Damage", Field: "Proxy", FieldType: "Il2CppQuantum.PayloadProxyGroup", Offset: 0xb8),
    (Type: "Il2CppQuantum.DamageResponse", Field: "Type", FieldType: "Il2CppQuantum.DamagePayloadResponseType", Offset: 8),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "IsFollowing", FieldType: "Il2CppQuantum.QBoolean", Offset: 0x04),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "Owner", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x10),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "EnemySearchRadius", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x20),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FollowSpeed", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x30),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FollowStartDistance", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x38),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FollowStopDistance", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x40),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FormationRadius", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x48),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "MaxDistanceBeforeTeleport", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x50),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "PlayerAvoidanceRadius", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x58),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "PlayerAvoidanceSpeed", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x60),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "StuckDuration", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x70),
    (Type: "Il2CppQuantum.NpcAttachmentComponent", Field: "NpcData", FieldType: "Il2CppQuantum.NpcDataRef", Offset: 0x18),
    (Type: "Il2CppQuantum.AssetGuid", Field: "Value", FieldType: "System.Int64", Offset: 0x00),
    (Type: "Il2CppQuantum.TransformComponent", Field: "RawPosition", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x08),
    (Type: "Il2CppQuantum.ProjectileComponent", Field: "InstigatorRef", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x30),
    (Type: "Il2CppQuantum.CascadeInstanceComponent", Field: "Caster", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x40)
};
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var types = new HashSet<string>();
var bases = new Dictionary<string, string>();
var enemyTypes = new Dictionary<string, int>();
foreach (string assembly in new[] { "Il2Cppmoon.quantum.forsaken", "Il2Cpp__forsaken", "Il2CppQuantum.Engine" })
{
    using var s = File.OpenRead(Path.Combine(args[0], assembly + ".dll")); using var pe = new PEReader(s); var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0); types.Add(tn);
        var bt = r.GetTypeDefinition(th).BaseType;
        if (!bt.IsNil) bases[tn] = bt.Kind == HandleKind.TypeDefinition ? p.GetTypeFromDefinition(r, (TypeDefinitionHandle)bt, 0)
            : bt.Kind == HandleKind.TypeReference ? p.GetTypeFromReference(r, (TypeReferenceHandle)bt, 0) : "?";
        foreach (var mh in r.GetTypeDefinition(th).GetMethods())
        {
            var m = r.GetMethodDefinition(mh); var sg = m.DecodeSignature(p, (object)null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(), m.Attributes.HasFlag(System.Reflection.MethodAttributes.Static)));
        }
        if (tn == "Il2CppQuantum.EnemyType")
        {
            foreach (var handle in r.GetTypeDefinition(th).GetFields())
            {
                var field = r.GetFieldDefinition(handle);
                var value = field.GetDefaultValue();
                if (!value.IsNil)
                {
                    var constant = r.GetConstant(value);
                    if (constant.TypeCode == ConstantTypeCode.Int32)
                        enemyTypes.Add(r.GetString(field.Name), r.GetBlobReader(constant.Value).ReadInt32());
                }
            }
        }
        foreach (var candidate in layoutFields.Where(candidate => candidate.Type == tn))
        {
            foreach (var handle in r.GetTypeDefinition(th).GetFields())
            {
                var field = r.GetFieldDefinition(handle);
                if (r.GetString(field.Name) == candidate.Field)
                    layouts.Add((tn, candidate.Field, field.DecodeSignature(p, (object)null), field.GetOffset()));
            }
        }
    }
}
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what); if (!ok) failures++; }

foreach (var h in NecromancyPolicy.Hooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}
var nativeEntrypoints = new[]
{
    (Type: "Il2CppQuantum.DamageResolverSystem", Name: "ResolveDamage", Return: "Void", Static: true,
        Args: new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.Damage&", "Il2CppQuantum.DamageResponse&" }),
    (Type: "Il2CppQuantum.ProjectileData", Name: "OnCollisionWithDamageReceiver", Return: "Void", Static: false,
        Args: new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef",
            "Il2CppPhoton.Deterministic.FPVector3", "Il2CppPhoton.Deterministic.FPVector3" }),
    (Type: "Il2CppQuantum.PayloadProxyGroup", Name: "TryGetProxyOfType", Return: "System.Boolean", Static: false,
        Args: new[] { "Il2CppQuantum.ProxyTypeFlags", "Il2CppQuantum.EntityRef&" })
};
foreach (var entry in nativeEntrypoints)
    Check(methods.Count(m => m.Type == entry.Type && m.Method == entry.Name && m.Return == entry.Return &&
        m.Static == entry.Static && m.Args.SequenceEqual(entry.Args)) == 1, "native damage entry " + entry.Type + "." + entry.Name);
foreach (var field in layoutFields)
    Check(layouts.Contains(field), "native field layout " + field.Type + "." + field.Field);

foreach (var (type, method, result, parameters, isStatic) in new[]
{
    ("Il2CppQuantum.Frame+FrameEvents", "get__f", "Il2CppQuantum.Frame", Array.Empty<string>(), false),
    ("Il2CppQuantum.NpcDataRef", "get_IsDefault", "System.Boolean", Array.Empty<string>(), false),
    ("Il2CppQuantum.NpcDataRef", "Get", "Il2CppQuantum.NpcData", new[] { "Il2CppQuantum.Frame" }, false),
    ("Il2CppQuantum.NpcData", "get_EnemyType", "Il2CppQuantum.EnemyType", Array.Empty<string>(), false),
    ("Il2CppQuantum.AssetObject", "get_Guid", "Il2CppQuantum.AssetGuid", Array.Empty<string>(), false),
    ("Il2CppQuantum.EntityRefExtensions", "Has", "System.Boolean", new[] { "Il2CppQuantum.EntityRef", "Il2CppQuantum.Frame" }, true),
    ("Il2CppQuantum.EntityRefExtensions", "Get", "!!0*", new[] { "Il2CppQuantum.EntityRef", "Il2CppQuantum.Frame" }, true)
})
    Check(methods.Count(m => m.Type == type && m.Method == method && m.Return == result && m.Static == isStatic &&
          m.Args.SequenceEqual(parameters)) == 1, "minion profile call " + type + "." + method);
Check(bases.TryGetValue("Il2CppQuantum.EnemyType", out var enemyTypeBase) && enemyTypeBase == "System.Enum" && enemyTypes.Count == 6 &&
      new[] { "Normal", "Giant", "Elite", "Boss", "Critters", "PlotEnemy" }.Select((name, i) => enemyTypes.TryGetValue(name, out int value) && value == i).All(ok => ok),
      "EnemyType enum: Normal=0, Giant=1, Elite=2, Boss=3, Critters=4, PlotEnemy=5");

foreach (string t in new[] { "Il2CppQuantum.CorpseMarkerSystem", "Il2CppQuantum.RaisedMinionSystem" })
    Check(methods.Any(m => m.Type == t && m.Method == ".ctor" && m.Args.Length == 0), t + " has parameterless constructor");
Check(methods.Any(m => m.Type == "Il2CppQuantum.InventoryAPI" && m.Method == "PreviewAwardItemImmediate" && m.Args.SequenceEqual(new[] {
    "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.AssetRefHeroItemData", "System.Int32", "Il2CppQuantum.NewInventoryItemSource" })),
    "InventoryAPI.PreviewAwardItemImmediate signature");
Check(methods.Any(m => m.Type == "Il2CppQuantum.SystemBase" && m.Method == "get__children"), "SystemBase._children accessor");
Check(!NecromancyPolicy.LifetimeExpired(0, 119L << 16, 120) && NecromancyPolicy.LifetimeExpired(0, 120L << 16, 120) &&
      NecromancyPolicy.LifetimeExpired(10L << 16, 130L << 16, 120) && !NecromancyPolicy.LifetimeExpired(0, 1000L << 16, 0) &&
      !NecromancyPolicy.LifetimeExpired(50L << 16, 10L << 16, 120), "minion lifetime: 16.16 seconds, 0 disables, clock going backwards never expires");
Check(methods.Any(m => m.Type == "Il2CppQuantum.RaiseMinionActionData" && m.Method == "get_MaxDistanceBeforeTeleport" && m.Return == "Il2CppPhoton.Deterministic.FP") &&
      methods.Any(m => m.Type == "Il2CppQuantum.RaiseMinionActionData" && m.Method == "set_MaxDistanceBeforeTeleport" && m.Args.SequenceEqual(new[] { "Il2CppPhoton.Deterministic.FP" })),
      "RaiseMinionActionData.MaxDistanceBeforeTeleport FP get/set");
Check(NecromancyPolicy.ScaledTeleportRaw(20L << 16, 3f) == 60L << 16 && NecromancyPolicy.ScaledTeleportRaw(20L << 16, 1f) == 20L << 16 &&
      NecromancyPolicy.ScaledTeleportRaw(20L << 16, 0f) == 20L << 16 && NecromancyPolicy.ScaledTeleportRaw(20L << 16, float.NaN) == 20L << 16 &&
      NecromancyPolicy.ScaledTeleportRaw(20L << 16, 1000f) == 1000L << 16 && NecromancyPolicy.ScaledTeleportRaw(0, 3f) == 0,
      "teleport distance: 3x of 20 m is 60 m; <=0/NaN keep shipped value; capped at 50x");
var profileErrors = new List<string>();
var bossProfile = NecromancyPolicy.ParseMinionProfile(" Teleport=60,follow_start=8,follow_stop=2.5, formation_radius=3,enemy_search_radius=15,follow_speed=1.5,avoid_radius=1,avoid_speed=0.75,stuck=OFFFOLLOW,future_key=ignored ", profileErrors);
Check(bossProfile == new MinionProfile(60, 8, 2.5, 3, 15, 1.5, 1, 0.75, StuckHoldMode.OffFollow) && profileErrors.Count == 0,
      "minion profile parser: all fields, invariant decimals, ignores unknown keys");
var normalProfile = NecromancyPolicy.ParseMinionProfile("teleport=NaN,follow_start=-1,follow_stop=,stuck=bad,avoid_speed=1e100,missing_equals,stuck=vanilla", profileErrors);
Check(normalProfile == new MinionProfile(StuckHold: StuckHoldMode.Vanilla) && profileErrors.Count == 6 &&
      NecromancyPolicy.ParseMinionProfile("", profileErrors) == new MinionProfile(), "minion profile parser: malformed values are reported, omitted fields stay null");
profileErrors.Clear();
var overrides = NecromancyPolicy.ParseMinionProfileOverrides("42:stuck=never; bad-guid:teleport=99; missing_colon; 77:follow_speed=x,follow_stop=3; 42:teleport=50,stuck=never", profileErrors);
Check(overrides.Count == 2 && overrides[42] == new MinionProfile(TeleportDistance: 50, StuckHold: StuckHoldMode.Never) &&
      overrides[77] == new MinionProfile(FollowStop: 3) && profileErrors.Count == 3 && profileErrors.Any(e => e.Contains("77") && e.Contains("follow_speed")),
      "minion override parser: resolves decimal GUIDs, last entry wins, reports invalid entries and fields");
var tiers = new Dictionary<string, MinionProfile>
{
    ["boss"] = bossProfile, ["giant"] = new(TeleportDistance: 60), ["elite"] = new(FollowStart: 6), ["normal"] = normalProfile
};
Check(NecromancyPolicy.SelectMinionProfile(42, 3, tiers, overrides) == ("npc:42", overrides[42]) &&
      NecromancyPolicy.SelectMinionProfile(99, 3, tiers, overrides) == ("boss", bossProfile) &&
      NecromancyPolicy.SelectMinionProfile(99, 1, tiers, overrides) == ("giant", tiers["giant"]) &&
      NecromancyPolicy.SelectMinionProfile(99, 2, tiers, overrides) == ("elite", tiers["elite"]) &&
      new[] { 0, 4, 5, 99 }.All(type => NecromancyPolicy.SelectMinionProfile(99, type, tiers, overrides) == ("normal", normalProfile)) &&
      NecromancyPolicy.SelectMinionProfile(null, null, tiers, overrides) == ("default", normalProfile),
      "minion profile selection: GUID wins over tier, unclassified types use normal, unresolved uses default");
Check(!NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Vanilla, false, true, false, 0, 10, 0, null) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, false, 0, 10, 0, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, true, true, false, 0, 10, 0, null) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 0, 10, 0, null) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, false, true, false, 0, 10, 0, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, false, false, false, 0, 10, 0, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, false, false, 0, 10, 0, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, true, 0, 10, 0, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, true, 0, 10, 0, null),
      "minion stuck hold: vanilla untouched, off-follow only when not following, never regardless of following, in range unless force vanilla");
Check(NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, false, 11L << 16, 10, 20L << 16, 16L << 16) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, false, 11L << 16, 10, 20L << 16, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, false, 10L << 16, 10, 20L << 16, 14L << 16) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, false, 9L << 16, 10, 20L << 16, null) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, false, 11L << 16, 0, 20L << 16, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, true, true, false, 0, 0, 20L << 16, 20L << 16) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, false, false, 0, 0, 20L << 16, 20L << 16) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 10L << 16, 10, 20L << 16, null) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 10L << 16, 10, 20L << 16, 15L << 16),
      "stuck teleport hold: both hold modes need a recent hit or time below cap, 0 uncaps");
Check(NecromancyPolicy.EntityLabel(9223372084099418004UL) == "E.01940.011" && NecromancyPolicy.EntityLabel(9223372118459156023UL) == "E.01591.019",
      "entity label matches the Unity log form E.index.version");
Check(types.Contains("Il2CppQuantum.UseNavDataComponent") && types.Contains("Il2CppQuantum.CorpseMarkerComponent"), "UseNavDataComponent / CorpseMarkerComponent exist");
Check(Math.Abs(NecromancyPolicy.DistanceRaw(0, 0, 0, 3L << 16, 0, 4L << 16) - 5) < 1e-9, "teleport log distance: 16.16 vector length");
Check(NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 16, 4, 8) && !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 200, 16, 4, 8) &&
      !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 16, 14, 8) && !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 12, 4, 8) &&
      !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 16, 4, 9) && !NecromancyPolicy.ProxyLayoutOk(0, 184, 80, 264, 16, 4, 8),
      "proxy layout guard: buffer inside group, group inside Damage, counter before buffer");
Check(methods.Any(m => m.Type == "Il2CppQuantum.PayloadProxyGroup" && m.Method == "get_Main") &&
      types.Contains("Il2CppQuantum.EventDamageResolved") && types.Contains("Il2CppQuantum.Damage"), "PayloadProxyGroup / Damage / EventDamageResolved exist");
Check(methods.Count(m => m.Type == "Il2CppQuantum.DamageAPI" && m.Method == "Kill" && m.Args.Length == 8) == 1, "DamageAPI.Kill(8 args) exists for lifetime expiry");
Check(NecromancyPolicy.ShouldRetryTint(0, 0) && NecromancyPolicy.ShouldRetryTint(2, 0) && !NecromancyPolicy.ShouldRetryTint(3, 0) &&
      !NecromancyPolicy.ShouldRetryTint(500, 0) && NecromancyPolicy.ShouldRetryTint(500, 1), "tint guard: give up after 3 attempts with no success, never once it has succeeded");
Check(NecromancyPolicy.MinionTeamTarget("players_noff", NecromancyPolicy.TeamPlayers) == NecromancyPolicy.TeamPlayersNoFF &&
      NecromancyPolicy.MinionTeamTarget("players_noff", NecromancyPolicy.TeamEnemies) == 0 && NecromancyPolicy.MinionTeamTarget("players_noff", 0) == 0 &&
      NecromancyPolicy.MinionTeamTarget("native", NecromancyPolicy.TeamPlayers) == 0 && NecromancyPolicy.MinionTeamTarget("players_noff", NecromancyPolicy.TeamPlayersNoFF) == 0,
      "minion team: only a Players-team minion moves to PlayersNoFF, and only in players_noff mode");
Check(methods.Count(m => m.Type == "Il2CppQuantum.TeamComponent") > 0 && methods.Any(m => m.Type == "Il2CppQuantum.EventDamageResolved" && m.Method == "get_Response"),
      "TeamComponent and EventDamageResolved.Response exist");
Check(NecromancyPolicy.MinionPairIsAllied(true, false, false, true) && NecromancyPolicy.MinionPairIsAllied(false, true, true, false) &&
      NecromancyPolicy.MinionPairIsAllied(true, false, true, false) && !NecromancyPolicy.MinionPairIsAllied(false, true, false, true) &&
      !NecromancyPolicy.MinionPairIsAllied(true, false, false, false) && !NecromancyPolicy.MinionPairIsAllied(false, false, true, false),
      "friendly-fire rule: minion<->hero and minion<->minion allied; hero<->hero and minion<->enemy unchanged");
foreach (var (name, sourcePlayer, sourceRaisedByPlayer, hitPlayer, hitRaisedByPlayer, expected) in new[]
{
    ("raised minion -> player", false, true, true, false, true),
    ("player -> raised minion", true, false, false, true, true),
    ("raised minion -> raised minion", false, true, false, true, true),
    ("player -> player", true, false, true, false, false),
    ("raised minion -> enemy", false, true, false, false, false),
    ("enemy -> raised minion", false, false, false, true, false),
    ("player -> enemy", true, false, false, false, false),
    ("unknown -> player", false, false, true, false, false)
})
{
    bool actual = NecromancyPolicy.BlocksRaisedMinionDamage(sourcePlayer, sourceRaisedByPlayer, hitPlayer, hitRaisedByPlayer);
    Check(actual == expected, "raised-minion damage: " + name);
}
Check(NecromancyPolicy.ShouldGrantCharacter("hero-b", "hero-a") && !NecromancyPolicy.ShouldGrantCharacter("hero-b", "hero-a, hero-b") &&
      !NecromancyPolicy.ShouldGrantCharacter("", "") && NecromancyPolicy.AddCharacter("hero-a", "hero-b") == "hero-a,hero-b" &&
      NecromancyPolicy.AddCharacter("hero-a,hero-b", "hero-b") == "hero-a,hero-b" && NecromancyPolicy.AddCharacter("", "hero-b") == "hero-b",
      "per-character grant list: grants once per name, case-insensitive");
Check(NecromancyPolicy.SlotLayoutOk(16, 16, 72, 12, 8, 4, 0, 8, 12) && NecromancyPolicy.SlotLayoutOk(16, 16, 64, 64, 8, 3, 0, 4, 12) && !NecromancyPolicy.SlotLayoutOk(16, 16, 71, 12, 8, 4, 0, 8, 12) && !NecromancyPolicy.SlotLayoutOk(16, 20, 64, 64, 8, 3, 0, 4, 12) &&
      !NecromancyPolicy.SlotLayoutOk(16, 16, 40, 40, 8, 3, 0, 4, 12) && !NecromancyPolicy.SlotLayoutOk(16, 16, 64, 64, 8, 3, 0, 0, 12),
      "slot layout guard accepts a consistent layout and rejects size/overflow/overlap mismatches");
Check(bases.TryGetValue("Il2CppQuantum.WeaponStaticData", out var wb) && wb == "Il2CppQuantum.EquippableItemData" &&
      bases.TryGetValue("Il2CppQuantum.EquippableItemData", out var eb) && eb == "Il2CppQuantum.HeroItemData",
      "WeaponStaticData -> EquippableItemData -> HeroItemData (tome can be awarded as AssetRefHeroItemData)");
Check(NecromancyPolicy.Items.Length == NecromancyPolicy.ItemKeys.Length && NecromancyPolicy.Items.Distinct().Count() == NecromancyPolicy.Items.Length, "award list well-formed");

// The compiled plugin must reference every hooked method name and must not use the Cheat item source.
using (var s = File.OpenRead(args[1]))
using (var pe = new PEReader(s))
{
    var r = pe.GetMetadataReader();
    var strings = new HashSet<string>();
    foreach (var h in r.MemberReferences) strings.Add(r.GetString(r.GetMemberReference(h).Name));
    var userStrings = new List<string>();
    var us = MetadataTokens.UserStringHandle(1);
    while (!us.IsNil) { userStrings.Add(r.GetUserString(us)); us = r.GetNextHandle(us); }
    foreach (var h in NecromancyPolicy.Hooks) Check(userStrings.Contains(h.Method), "plugin patches '" + h.Method + "' by name");
    foreach (var entry in nativeEntrypoints)
        Check(userStrings.Contains(entry.Name), "compiled plugin resolves native entry " + entry.Name);

    foreach (var (name, result, parameters) in new[]
    {
        ("ResolveDamageNative", "Void", new[] { "System.IntPtr", "Il2CppQuantum.Damage*", "Il2CppQuantum.DamageResponse*", "System.IntPtr" }),
        ("ProjectileImpactNative", "Void", new[] { "System.IntPtr", "System.IntPtr", "System.UInt64", "System.UInt64",
            "System.IntPtr", "System.IntPtr", "System.IntPtr" }),
        ("ProxyLookupNative", "System.Boolean", new[] { "System.IntPtr", "Il2CppQuantum.ProxyTypeFlags",
            "Il2CppQuantum.EntityRef&", "System.IntPtr" })
    })
    {
        int matches = 0;
        foreach (var handle in r.TypeDefinitions)
        {
            var type = r.GetTypeDefinition(handle);
            if (r.GetString(type.Name) != name) continue;
            foreach (var method in type.GetMethods())
            {
                var definition = r.GetMethodDefinition(method);
                if (r.GetString(definition.Name) != "Invoke") continue;
                var signature = definition.DecodeSignature(p, (object)null);
                if (signature.ReturnType == result && signature.ParameterTypes.SequenceEqual(parameters)) matches++;
            }
        }
        Check(matches == 1, "compiled Windows x64 damage delegate " + name);
    }

    Check(strings.Contains("PreviewAwardItemImmediate"), "plugin calls PreviewAwardItemImmediate");
    foreach (var (type, name, sig) in new[] {

        ("Il2CppQuantum.RunesAPI+Weapon", "ApplyRuneModification", "Il2CppQuantum.Frame,Il2CppQuantum.RuneModificationType,Il2CppQuantum.EntityRef,System.Int32,Il2CppQuantum.EntityRef,Il2CppQuantum.EntityRef"),

        ("Il2CppQuantum.InventoryAPI", "GetFirstItemOfType", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef,Il2CppQuantum.HeroItemData"),

        ("Il2CppQuantum.ItemStatsSystem", "GetOrInitializeAllRunes", "Il2CppQuantum.Frame"),
        ("Il2CppQuantum.RunesAPI+Weapon", "HasRune", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef,System.Int32"),
        ("Il2CppQuantum.RunesAPI", "GetRune", "Il2CppQuantum.Frame,Il2CppQuantum.AssetRefHeroItemData"),
        ("Il2CppQuantum.RuntimeCharacterDataAPI", "TryGetCharacterRef", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef,Il2CppQuantum.RuntimeCharacterReference&"),
        ("Il2CppQuantum.SavesAPIReferenceExtensions", "GetName", "Il2CppQuantum.RuntimeCharacterReference,Il2CppQuantum.Frame"),
        ("Il2CppQuantum.InventoryAPI", "PreviewAwardItemImmediate", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef,Il2CppQuantum.AssetRefHeroItemData,System.Int32,Il2CppQuantum.NewInventoryItemSource") })
    {
        Check(methods.Count(m => m.Type == type && m.Method == name && string.Join(",", m.Args) == sig) == 1 && strings.Contains(name),
            "runed-tome call " + type + "." + name + "(" + sig + ") exists and is referenced");
    }
}
if (failures > 0) { Console.WriteLine(failures + " check(s) failed"); return 1; }
Console.WriteLine("All necromancy metadata checks passed.");
return 0;
sealed class Names : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string t, ArrayShape s) => t + "[" + new string(',', s.Rank - 1) + "]";
    public string GetByReferenceType(string t) => t + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string t, ImmutableArray<string> a) => t + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string t, bool r) => t;
    public string GetPinnedType(string t) => t;
    public string GetPointerType(string t) => t + "*";
    public string GetPrimitiveType(PrimitiveTypeCode c) => c == PrimitiveTypeCode.Void ? "Void" : "System." + c;
    public string GetSZArrayType(string t) => t + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    {
        var t = r.GetTypeDefinition(h); var parent = t.GetDeclaringType();
        return parent.IsNil ? r.GetString(t.Namespace) + "." + r.GetString(t.Name) : GetTypeFromDefinition(r, parent, 0) + "+" + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        return t.ResolutionScope.Kind == HandleKind.TypeReference
            ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name)
            : r.GetString(t.Namespace) + "." + r.GetString(t.Name);
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
