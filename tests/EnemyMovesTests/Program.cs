using System;
using System.Collections.Generic;
using EnemyMoves;

int passed = 0;
void Check(bool condition, string description)
{
    if (!condition)
        throw new Exception("FAIL: " + description);
    passed++;
}

// 1. DeletedBossMoves catalog integrity (11 specs, 12 action GUIDs across 6 Bosses).
Check(EnemyMovesPolicy.DeletedBossMoves.Length == 11, "DeletedBossMoves has 11 specs");
var bossMoveGuids = new HashSet<long>();
var seenGroups = new HashSet<EnemyMoveGroup>();
int followUpCount = 0;
foreach (var move in EnemyMovesPolicy.DeletedBossMoves)
{
    Check(move.ActionGuid > 0L, $"positive ActionGuid on {move.DebugName}");
    Check(bossMoveGuids.Add(move.ActionGuid), $"unique ActionGuid on {move.DebugName}");
    Check(!EnemyMovesPolicy.IsRejectedMove(move.ActionGuid), $"{move.DebugName} is not in RejectedMoves");
    Check(move.TargetControllerGuids != null && move.TargetControllerGuids.Length > 0, $"controllers non-empty on {move.DebugName}");
    foreach (long ctrl in move.TargetControllerGuids)
        Check(ctrl > 0L, $"positive controller GUID on {move.DebugName}");
    Check(move.TargetGroupIndices != null && move.TargetGroupIndices.Length > 0, $"group indices non-empty on {move.DebugName}");
    foreach (int idx in move.TargetGroupIndices)
        Check(idx >= 0, $"non-negative group index on {move.DebugName}");
    Check(move.MinDistanceRaw >= 0L && move.MaxDistanceRaw > move.MinDistanceRaw, $"valid distance range on {move.DebugName}");
    Check(move.MaxAngleDegRaw > 0L && move.CooldownRaw > 0L && move.WeightRaw > 0L, $"positive angle/cooldown/weight on {move.DebugName}");
    seenGroups.Add(move.Group);
    if (move.ComboFollowUpActionGuid > 0L)
    {
        followUpCount++;
        Check(move.ComboFollowUpActionGuid == 1601313452597030821L, "ChickenBat follow-up GUID matches QDB");
        Check(!EnemyMovesPolicy.IsRejectedMove(move.ComboFollowUpActionGuid), "follow-up GUID not rejected");
    }
}
Check(seenGroups.Count == 6, "all 6 Boss move groups represented");
Check(followUpCount == 1, "exactly 1 combo follow-up move (ChickenBat)");
Check(bossMoveGuids.Add(1601313452597030821L), "ChickenBat follow-up GUID distinct from primary GUIDs");

// 2. RejectedMoves guard (7 unsafe/empty-shell candidates).
Check(EnemyMovesPolicy.RejectedMoves.Length == 7, "RejectedMoves has 7 specs");
var rejectedGuids = new HashSet<long>();
foreach (var rej in EnemyMovesPolicy.RejectedMoves)
{
    Check(rej.ActionGuid > 0L, $"positive rejected GUID on {rej.AssetName}");
    Check(rejectedGuids.Add(rej.ActionGuid), $"unique rejected GUID on {rej.AssetName}");
    Check(EnemyMovesPolicy.IsRejectedMove(rej.ActionGuid), $"IsRejectedMove true for {rej.AssetName}");
    Check(!string.IsNullOrWhiteSpace(rej.Reason), $"reason present for {rej.AssetName}");
}
Check(!EnemyMovesPolicy.IsRejectedMove(3930887034832064931L), "IsRejectedMove false for valid Boar move");
Check(!EnemyMovesPolicy.IsRejectedMove(0L), "IsRejectedMove false for 0");
Check(!EnemyMovesPolicy.IsRejectedMove(-1L), "IsRejectedMove false for -1");

// 3. EnemyGrabs catalog (3 zero-ref grabs) and non-overlap with BossMoves/RejectedMoves.
Check(EnemyMovesPolicy.EnemyGrabs.Length == 3, "EnemyGrabs has 3 specs");
var grabGuids = new HashSet<long>();
foreach (var grab in EnemyMovesPolicy.EnemyGrabs)
{
    Check(grab.PairedActionGuid > 0L, $"positive grab GUID on {grab.Key}");
    Check(grabGuids.Add(grab.PairedActionGuid), $"unique grab GUID on {grab.Key}");
    Check(!bossMoveGuids.Contains(grab.PairedActionGuid), $"grab {grab.Key} does not collide with BossMoves");
    Check(!EnemyMovesPolicy.IsRejectedMove(grab.PairedActionGuid), $"grab {grab.Key} is not rejected");
    Check(grab.HostAssetGuid > 0L && grab.TargetGroupIndex >= 0, $"valid host on {grab.Key}");
    Check(grab.MinDistanceRaw >= 0L && grab.MaxDistanceRaw > grab.MinDistanceRaw, $"valid distance range on {grab.Key}");
    Check(grab.MaxAngleDegRaw > 0L && grab.CooldownRaw > 0L && grab.WeightRaw > 0L, $"positive angle/cooldown/weight on {grab.Key}");
}

// 4. Regression check for ConditionType enum constants (excavation had 0/1 instead of 100/200).
Check(EnemyMovesPolicy.CondAngle == 100, "CondAngle equals ConditionType.Angle (100)");
Check(EnemyMovesPolicy.CondDistance == 200, "CondDistance equals ConditionType.Distance (200)");
Check(EnemyMovesPolicy.CmpLessOrEqual == 2, "CmpLessOrEqual == 2");
Check(EnemyMovesPolicy.CmpInRange == 7, "CmpInRange == 7");

// 5. Co-op gate truth table (3 modes x 3 offline states).
Check(EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.Auto, true), "auto + offline=true -> allow");
Check(!EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.Auto, false), "auto + offline=false -> deny");
Check(!EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.Auto, null), "auto + offline=null -> fail-closed deny");
Check(!EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.On, true), "on + offline=true -> deny");
Check(!EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.On, false), "on + offline=false -> deny");
Check(!EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.On, null), "on + offline=null -> deny");
Check(EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.Off, true), "off + offline=true -> allow");
Check(EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.Off, false), "off + offline=false -> allow");
Check(EnemyMovesPolicy.AllowInjection(EnemyMovesCoopMode.Off, null), "off + offline=null -> allow");

// 6. ParseCoopMode / CoopModeText round-trip and fallbacks.
Check(EnemyMovesPolicy.ParseCoopMode("auto") == EnemyMovesCoopMode.Auto, "parse auto");
Check(EnemyMovesPolicy.ParseCoopMode("ON") == EnemyMovesCoopMode.On, "parse ON");
Check(EnemyMovesPolicy.ParseCoopMode("safe") == EnemyMovesCoopMode.On, "parse safe");
Check(EnemyMovesPolicy.ParseCoopMode("false") == EnemyMovesCoopMode.Off, "parse false");
Check(EnemyMovesPolicy.ParseCoopMode("garbage") == EnemyMovesCoopMode.Auto, "parse garbage -> auto");
Check(EnemyMovesPolicy.CoopModeText(EnemyMovesCoopMode.Auto) == "auto", "CoopModeText auto");
Check(EnemyMovesPolicy.CoopModeText(EnemyMovesCoopMode.On) == "on", "CoopModeText on");
Check(EnemyMovesPolicy.CoopModeText(EnemyMovesCoopMode.Off) == "off", "CoopModeText off");

// 7. Transactional Commit rollback test.
var log = new List<string>();
bool threw = false;
try
{
    EnemyMovesPolicy.Commit(new (Action Apply, Action Undo)[]
    {
        (() => log.Add("apply1"), () => log.Add("undo1")),
        (() => log.Add("apply2"), () => log.Add("undo2")),
        (() => throw new InvalidOperationException("boom"), () => log.Add("undo3")),
        (() => log.Add("apply4"), () => log.Add("undo4")),
    });
}
catch (InvalidOperationException)
{
    threw = true;
}
Check(threw, "Commit rethrows failing edit");
Check(string.Join(",", log) == "apply1,apply2,undo2,undo1", "Commit rolls back in reverse order without running edit4");

// 8. ContainsActionGuid, preference keys, config digest, and log batching.
var existingGuids = new long[] { 615924519758048874L, 4178070837463008124L };
Check(EnemyMovesPolicy.ContainsActionGuid(existingGuids, 615924519758048874L), "ContainsActionGuid hits existing");
Check(!EnemyMovesPolicy.ContainsActionGuid(existingGuids, 845794587819195911L), "ContainsActionGuid misses absent");
Check(!EnemyMovesPolicy.ContainsActionGuid(null, 615924519758048874L), "ContainsActionGuid handles null");
Check(!EnemyMovesPolicy.ContainsActionGuid(existingGuids, 0L), "ContainsActionGuid rejects 0");

var prefKeys = new HashSet<string>();
foreach (EnemyMoveGroup g in Enum.GetValues(typeof(EnemyMoveGroup)))
{
    string key = EnemyMovesPolicy.MoveGroupPreferenceKey(g);
    Check(key.StartsWith("enable_moves_", StringComparison.Ordinal), $"pref key prefix on {g}");
    Check(prefKeys.Add(key), $"unique pref key on {g}");
    Check(!string.IsNullOrWhiteSpace(EnemyMovesPolicy.MoveGroupDisplayName(g)), $"display name on {g}");
}

var groupsAllOn = new Dictionary<EnemyMoveGroup, bool>();
foreach (EnemyMoveGroup g in Enum.GetValues(typeof(EnemyMoveGroup)))
    groupsAllOn[g] = true;
ulong d1 = EnemyMovesPolicy.ComputeConfigDigest("0.1.0", true, groupsAllOn, true);
ulong d2 = EnemyMovesPolicy.ComputeConfigDigest("0.1.0", true, groupsAllOn, true);
Check(d1 == d2, "ComputeConfigDigest deterministic");
groupsAllOn[EnemyMoveGroup.Warrick] = false;
ulong d3 = EnemyMovesPolicy.ComputeConfigDigest("0.1.0", true, groupsAllOn, true);
Check(d1 != d3, "ComputeConfigDigest changes when group toggles");
ulong d4 = EnemyMovesPolicy.ComputeConfigDigest("0.1.0", true, groupsAllOn, false);
Check(d3 != d4, "ComputeConfigDigest changes when grabs toggle");

Check(!EnemyMovesPolicy.ShouldFlushLogBatch(0, true, 1000, 0), "empty batch does not flush");
Check(EnemyMovesPolicy.ShouldFlushLogBatch(1, true, 0, 1000), "forced batch flushes");
Check(EnemyMovesPolicy.ShouldFlushLogBatch(64, false, 0, 1000), "full batch flushes");
Check(EnemyMovesPolicy.ShouldFlushLogBatch(5, false, 1000, 1000), "interval elapsed flushes");
Check(!EnemyMovesPolicy.ShouldFlushLogBatch(5, false, 999, 1000), "small early batch waits");

Console.WriteLine($"PASS: EnemyMovesTests ({passed} assertions passed, 0 failed)");
