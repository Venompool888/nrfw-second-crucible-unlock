using System;
using System.Collections.Generic;
using System.Linq;
using BossRematch;

int passed = 0;

void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
    passed++;
}

// 1. Version and public build 22928553 metadata constants.
Check(BossRematchPolicy.RequestFresh(10000, 10000) && !BossRematchPolicy.RequestFresh(10001, 10000), "expiry boundary");
for (int mask = 0; mask < 128; ++mask)
{
    bool Bit(int i) => (mask & (1 << i)) != 0;
    Check(BossRematchPolicy.PanelChord(Bit(0), Bit(1), Bit(2), Bit(3), Bit(4), Bit(5), Bit(6)) == (mask == 25), "physical Ctrl+F8 truth table");
}
Check(BossRematchPolicy.Version == "0.1.0-combo.20261203-1", "Expected preflight ticket version");
Check(Preflight.Policy.PrefixTarget(true, false, false), "static typed target before export needs no storage");
Check(!Preflight.Policy.PrefixTarget(true, true, false), "stripped target must not pass even if resolvable");
Check(!Preflight.Policy.PrefixTarget(false, false, false), "missing or wrong-type target");
Check(!Preflight.Policy.PrefixTarget(true, false, true), "dynamic target not exportable");
Check(Preflight.Policy.Collider(false, false) == Preflight.ColliderResult.Reject, "required collider missing");
Check(Preflight.Policy.Collider(false, true) == Preflight.ColliderResult.Warn, "optional collider missing");
Check(Preflight.Policy.Collider(true, false) == Preflight.ColliderResult.Accept, "resolved required collider");
Check(BossRematchPolicy.ExpectedSteamBuildId == "22928553", "Expected Steam build 22928553");
Check(BossRematchPolicy.ExpectedGameAssemblySize == 217805824L, "GameAssembly.dll size constant");
Check(BossRematchPolicy.ExpectedGlobalMetadataSize == 31206504L, "global-metadata.dat size constant");
Check(BossRematchPolicy.ExpectedQuantumDatabaseSize == 553621468L, "quantumDatabase.bin size constant");
Check(BossRematchPolicy.BalakTawResetStrategyGuid == 138711127523032342L, "Balak Taw reset strategy GUID");
Check(BossRematchPolicy.BalakTawResetActivityGuid == 950142307388159431L, "Balak Taw reset activity GUID");

foreach (long host in BossRematchPolicy.DeletedBossMoves.SelectMany(m => m.TargetControllerGuids)
    .Concat(BossRematchPolicy.EnemyGrabs.Where(g => g.HostKind == HostAssetKind.AiController).Select(g => g.HostAssetGuid)).Distinct())
    Check(BossRematchPolicy.ReceiverPrototypes.TryGetValue(host, out var prototypes) && prototypes.Length > 0 && prototypes.All(p => p > 0),
        "every injected controller has QDB receiver prototypes: " + host);

// 2. Overworld Boss catalog integrity & uniqueness (Module A).
Check(BossRematchPolicy.OverworldBosses.Length == 10, "Expected 10 overworld Boss entries");
var bossKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
var strategyGuids = new HashSet<long>();
var spawnerGuids = new HashSet<long>();
var zoneGuids = new HashSet<int>();

foreach (var boss in BossRematchPolicy.OverworldBosses)
{
    Check(!string.IsNullOrWhiteSpace(boss.Key), "Boss key non-empty");
    Check(!string.IsNullOrWhiteSpace(boss.DisplayName), "Boss display name non-empty");
    Check(bossKeys.Add(boss.Key), "Duplicate Boss key: " + boss.Key);
    Check(boss.PrimaryStrategyGuid > 0L, "Positive strategy GUID: " + boss.Key);
    Check(strategyGuids.Add(boss.PrimaryStrategyGuid), "Duplicate primary strategy GUID: " + boss.PrimaryStrategyGuid);
    Check(zoneGuids.Add(boss.ZoneGuid), "Duplicate ZoneGuid: " + boss.ZoneGuid);
    Check(boss.SpawnerOverrideGuids.Length >= 1, "At least 1 spawner override GUID: " + boss.Key);
    Check(boss.DefeatWorldEventGuid > 0L, "Positive defeat WorldEvent GUID: " + boss.Key);
    Check(boss.DefeatWorldEventState > 0L && (boss.DefeatWorldEventState & (boss.DefeatWorldEventState - 1)) == 0,
        "DefeatWorldEventState must be single bit flag: " + boss.Key);

    Check(BossRematchPolicy.TryGetBossByKey(boss.Key, out var byKey) && byKey == boss, "Lookup by key: " + boss.Key);
    Check(BossRematchPolicy.TryGetBossByStrategyGuid(boss.PrimaryStrategyGuid, out var byStrat) && byStrat == boss,
        "Lookup by primary strategy GUID: " + boss.Key);

    foreach (long alias in boss.AliasStrategyGuids)
    {
        Check(alias > 0L, "Positive alias strategy GUID: " + boss.Key);
        Check(strategyGuids.Add(alias), "Duplicate alias strategy GUID: " + alias);
        Check(BossRematchPolicy.TryGetBossByStrategyGuid(alias, out var byAlias) && byAlias == boss,
            "Lookup by alias strategy GUID: " + alias);
    }

    foreach (long spawnerGuid in boss.SpawnerOverrideGuids)
    {
        Check(spawnerGuid > 0L, "Positive spawner override GUID: " + boss.Key);
        Check(spawnerGuids.Add(spawnerGuid), "Duplicate spawner override GUID: " + spawnerGuid);
        Check(BossRematchPolicy.TryGetBossBySpawnerOverrideGuid(spawnerGuid, out var bySpawner) && bySpawner == boss,
            "Lookup by spawner override GUID: " + spawnerGuid);
    }
}

// Negative lookups: Crucible BossRush strategies must NOT be treated as overworld rematch Bosses!
long[] crucibleBossRushGuids =
{
    2562736345107370239L, // bossRushWarrickBossBattleDirectorStrategy
    1603136790074942115L, // bossRushDarakBossBattleDirectorStrategy
    3131818742681019273L, // bossRushExecutionerBossBattleDirectorStrategy
    0L,
    -1L,
};
foreach (long nonOverworld in crucibleBossRushGuids)
{
    Check(!BossRematchPolicy.TryGetBossByStrategyGuid(nonOverworld, out _),
        "Crucible/invalid strategy GUID must not match overworld Boss catalog: " + nonOverworld);
}
Check(!BossRematchPolicy.TryGetBossByKey("", out _), "Empty key rejected");
Check(!BossRematchPolicy.TryGetBossByKey("nonexistent_boss", out _), "Unknown key rejected");
Check(!BossRematchPolicy.TryGetBossBySpawnerOverrideGuid(3038479359606896608L, out _),
    "Generic non-overworld bossEnemySpawnerOverride must not match");

// 3. Module B deleted Boss moves integrity, uniqueness, and rejected-move safety fence.
Check(BossRematchPolicy.DeletedBossMoves.Length == 11, "Expected 11 audited deleted Boss move specs");
Check(BossRematchPolicy.RejectedMoves.Length == 7, "Expected 7 audited rejected move records");

var allMoveActionGuids = new HashSet<long>();
var coveredMoveGroups = new HashSet<BossMoveGroup>();
foreach (var move in BossRematchPolicy.DeletedBossMoves)
{
    Check(!string.IsNullOrWhiteSpace(move.DebugName), "Move debug name non-empty");
    Check(move.ActionGuid > 0L, "Positive action GUID: " + move.DebugName);
    Check(allMoveActionGuids.Add(move.ActionGuid), "Duplicate Module B action GUID: " + move.ActionGuid);
    Check(!BossRematchPolicy.IsRejectedMove(move.ActionGuid), "Active move must not be in rejected list: " + move.ActionGuid);
    if (move.ComboFollowUpActionGuid != 0L)
    {
        Check(move.ComboFollowUpActionGuid > 0L, "Positive combo follow-up GUID");
        Check(allMoveActionGuids.Add(move.ComboFollowUpActionGuid), "Duplicate combo follow-up GUID: " + move.ComboFollowUpActionGuid);
        Check(!BossRematchPolicy.IsRejectedMove(move.ComboFollowUpActionGuid), "Combo follow-up must not be rejected");
    }
    Check(move.TargetControllerGuids.Length >= 1, "At least 1 target controller: " + move.DebugName);
    Check(move.TargetControllerGuids.Distinct().Count() == move.TargetControllerGuids.Length,
        "No duplicate target controllers in move: " + move.DebugName);
    Check(move.TargetGroupIndices.Length >= 1 && move.TargetGroupIndices.All(g => g >= 0),
        "Valid target group indices: " + move.DebugName);
    Check(move.MaxDistanceRaw > move.MinDistanceRaw && move.MinDistanceRaw >= 0L,
        "Valid distance range: " + move.DebugName);
    Check(move.CooldownRaw > 0L && move.WeightRaw > 0L && move.MaxAngleDegRaw > 0L,
        "Positive cooldown/weight/angle: " + move.DebugName);
    coveredMoveGroups.Add(move.Group);
}

var prefKeys = new HashSet<string>(StringComparer.Ordinal);
foreach (BossMoveGroup grp in Enum.GetValues(typeof(BossMoveGroup)))
{
    Check(coveredMoveGroups.Contains(grp), "Every BossMoveGroup must have at least 1 audited move: " + grp);
    Check(prefKeys.Add(BossRematchPolicy.MoveGroupPreferenceKey(grp)), "Unique preference key for " + grp);
    Check(!string.IsNullOrWhiteSpace(BossRematchPolicy.MoveGroupDisplayName(grp)), "Display name for " + grp);
}

// Negative safety checks for explicitly rejected unsafe/empty moves.
var rejectedGuids = new HashSet<long>();
foreach (var rej in BossRematchPolicy.RejectedMoves)
{
    Check(rej.ActionGuid > 0L && !string.IsNullOrWhiteSpace(rej.Reason), "Valid rejection audit record");
    Check(rejectedGuids.Add(rej.ActionGuid), "Unique rejected GUID: " + rej.ActionGuid);
    Check(BossRematchPolicy.IsRejectedMove(rej.ActionGuid), "IsRejectedMove true for " + rej.AssetName);
    Check(!allMoveActionGuids.Contains(rej.ActionGuid), "Rejected move leaked into active pool: " + rej.AssetName);
}
Check(BossRematchPolicy.IsRejectedMove(1187078218914524741L), "Caretaker blind loop MUST stay rejected (softlock)");
Check(BossRematchPolicy.IsRejectedMove(4342675607959662850L), "Boar ENDTeleport MUST stay rejected (0 hitboxes)");
Check(BossRematchPolicy.IsRejectedMove(267877945282115981L), "DarakMutantHead leap MUST stay rejected (no AI host)");

// 4. Module C enemy grabs integrity & uniqueness.
Check(BossRematchPolicy.EnemyGrabs.Length == 3, "Expected 3 zero-ref enemy grab specs");
var grabGuids = new HashSet<long>();
var grabHostGuids = new HashSet<long>();
foreach (var grab in BossRematchPolicy.EnemyGrabs)
{
    Check(!string.IsNullOrWhiteSpace(grab.Key) && !string.IsNullOrWhiteSpace(grab.DebugName), "Grab key/name");
    Check(grab.PairedActionGuid > 0L && grabGuids.Add(grab.PairedActionGuid), "Unique grab paired action GUID: " + grab.Key);
    Check(!allMoveActionGuids.Contains(grab.PairedActionGuid), "Grab GUID distinct from Module B moves");
    Check(!BossRematchPolicy.IsRejectedMove(grab.PairedActionGuid), "Grab GUID not rejected");
    Check(grab.HostAssetGuid > 0L && grabHostGuids.Add(grab.HostAssetGuid), "Unique host asset GUID: " + grab.Key);
    Check(grab.TargetGroupIndex >= 0 && grab.MaxDistanceRaw > grab.MinDistanceRaw, "Valid grab target/range: " + grab.Key);
}
Check(BossRematchPolicy.EnemyGrabs.Single(g => g.PairedActionGuid == 1853068194898358548L).HostKind == HostAssetKind.AiController,
    "Plagued Boomer grab targets AiController");
Check(BossRematchPolicy.EnemyGrabs.Single(g => g.PairedActionGuid == 1686603590952391343L).HostKind == HostAssetKind.EnemyWeapon,
    "Inquisitor Halberd grab targets EnemyWeapon");
Check(BossRematchPolicy.EnemyGrabs.Single(g => g.PairedActionGuid == 2645188470280833217L).HostKind == HostAssetKind.EnemyWeapon,
    "DeadTide Curved Sword dash grab targets EnemyWeapon");

// 5. Single-player guard (including fail-closed negative cases).
Check(!BossRematchPolicy.IsSinglePlayerAllowed(true, -1), "Invalid player count fails closed");
Check(BossRematchPolicy.IsSinglePlayerAllowed(true, 1), "Offline 1 player allowed");
Check(BossRematchPolicy.IsSinglePlayerAllowed(true, 0), "Offline 0 connected allowed (before hero attach)");
Check(!BossRematchPolicy.IsSinglePlayerAllowed(false, 1), "Online session blocked even with 1 player");
Check(!BossRematchPolicy.IsSinglePlayerAllowed(true, 2), "2 connected players blocked");
Check(!BossRematchPolicy.IsSinglePlayerAllowed(null, 1), "Unknown offline flag fails closed");

// 6. Switch, bypass, cooldown, and reset policies (with negative cases).
Check(BossRematchPolicy.ClampCooldownSeconds(-5) == BossRematchPolicy.MinCooldownSeconds, "Clamp below min");
Check(BossRematchPolicy.ClampCooldownSeconds(9999) == BossRematchPolicy.MaxCooldownSeconds, "Clamp above max");
Check(BossRematchPolicy.ClampCooldownSeconds(30) == 30, "In-range cooldown unchanged");

long warrickStrat = 71944678000728249L;
long warrickSpawner = 2334977186177059711L;
Check(!BossRematchPolicy.ShouldBypassDefeatCheck(warrickStrat, true, false, Array.Empty<string>(), Array.Empty<string>()),
    "Disabled Boss does not bypass defeat check");
Check(BossRematchPolicy.ShouldBypassDefeatCheck(warrickStrat, true, false, new[] { "warrick" }, Array.Empty<string>()),
    "Explicitly enabled Boss bypasses defeat check in single-player");
Check(!BossRematchPolicy.ShouldBypassDefeatCheck(warrickStrat, false, true, new[] { "warrick" }, new[] { "warrick" }),
    "Multiplayer NEVER bypasses defeat check");
Check(BossRematchPolicy.ShouldBypassDefeatCheck(warrickStrat, true, false, Array.Empty<string>(), new[] { "warrick" }),
    "Pending manual reset bypasses defeat check");
Check(BossRematchPolicy.ShouldBypassDefeatCheck(warrickStrat, true, true, Array.Empty<string>(), Array.Empty<string>()),
    "autoRematchAll bypasses defeat check for known overworld Boss");
Check(!BossRematchPolicy.ShouldBypassDefeatCheck(2562736345107370239L, true, true, new[] { "warrick" }, Array.Empty<string>()),
    "autoRematchAll NEVER bypasses Crucible BossRush strategy");

Check(BossRematchPolicy.ShouldBypassSpawnerConditions(warrickSpawner, true, false, new[] { "warrick" }, Array.Empty<string>()),
    "Enabled Boss bypasses spawner conditions");
Check(!BossRematchPolicy.ShouldBypassSpawnerConditions(warrickSpawner, false, true, new[] { "warrick" }, Array.Empty<string>()),
    "Multiplayer NEVER bypasses spawner conditions");

// Auto-reset director rules: never interrupt Inactive / Pending (active fight) / Reseting.
Check(BossRematchPolicy.ShouldAutoResetDirector(BossRematchPolicy.BossStateUnavailable, true, true, 0.0, 15),
    "Unavailable Boss auto-resets immediately when enabled");
Check(!BossRematchPolicy.ShouldAutoResetDirector(BossRematchPolicy.BossStateDefeated, true, true, 14.9, 15),
    "Defeated Boss waits until cooldown expires");
Check(BossRematchPolicy.ShouldAutoResetDirector(BossRematchPolicy.BossStateDefeated, true, true, 15.0, 15),
    "Defeated Boss auto-resets once cooldown expires");
Check(!BossRematchPolicy.ShouldAutoResetDirector(BossRematchPolicy.BossStatePending, true, true, 999.0, 3),
    "Active combat (Pending) is NEVER auto-reset");
Check(!BossRematchPolicy.ShouldAutoResetDirector(BossRematchPolicy.BossStateInactive, true, true, 999.0, 3),
    "Already-ready (Inactive) Boss is not redundantly auto-reset");
Check(!BossRematchPolicy.ShouldAutoResetDirector(BossRematchPolicy.BossStateReseting, true, true, 999.0, 3),
    "Reseting Boss is not interrupted");
Check(!BossRematchPolicy.ShouldAutoResetDirector(BossRematchPolicy.BossStateDefeated, true, false, 999.0, 3),
    "Multiplayer disables auto-reset");

// Manual reset rules.
Check(BossRematchPolicy.ShouldAllowManualReset(BossRematchPolicy.BossStateDefeated, true, false), "Non-force reset allowed when Defeated");
Check(BossRematchPolicy.ShouldAllowManualReset(BossRematchPolicy.BossStateUnavailable, true, false), "Non-force reset allowed when Unavailable");
Check(!BossRematchPolicy.ShouldAllowManualReset(BossRematchPolicy.BossStatePending, true, false), "Non-force reset blocked during active fight");
Check(BossRematchPolicy.ShouldAllowManualReset(BossRematchPolicy.BossStatePending, true, true), "Force reset allowed in single-player");
Check(!BossRematchPolicy.ShouldAllowManualReset(BossRematchPolicy.BossStateDefeated, false, true), "Force reset blocked in multiplayer");

// Deduplication helper.
Check(BossRematchPolicy.ContainsActionGuid(new[] { 615924519758048874L, 4178070837463008124L }, 615924519758048874L),
    "Deduplication detects existing Executioner Shield swipe");
Check(!BossRematchPolicy.ContainsActionGuid(new[] { 615924519758048874L }, 845794587819195911L),
    "Deduplication allows distinct action GUID");
Check(!BossRematchPolicy.ContainsActionGuid(Array.Empty<long>(), 0L), "Zero GUID rejected");

Console.WriteLine($"PASS: BossRematchTests ({passed} assertions passed).");
