using System;
using System.Collections.Generic;
using System.Linq;
using BountiesWillem;

int passed = 0, failed = 0;

void Check(bool condition, string name)
{
    if (condition)
    {
        ++passed;
    }
    else
    {
        ++failed;
        Console.WriteLine("FAIL: " + name);
    }
}

// ---- 1. Version & Build Guard Constants -----------------------------------------------------
Check(BountiesWillemPolicy.Version == "0.1.0-combo.20261203-1", "version follows t103.1 convention");
Check(BountiesWillemPolicy.Version == "0.1.0-combo.20261203-1", "T-101 receipt version");
Check(BountiesWillemPolicy.TargetBuildId == "22928553", "target Steam build is public 22928553");
Check(BountiesWillemPolicy.ExpectedGameAssemblyBytes == 217805824L, "GameAssembly size constant matches build 22928553");
Check(BountiesWillemPolicy.ExpectedGlobalMetadataBytes == 31206504L, "global-metadata size constant matches build 22928553");
Check(BountiesWillemPolicy.ExpectedQuantumDatabaseBytes == 553621468L, "quantumDatabase size constant matches build 22928553");
Check(BountiesWillemPolicy.ValidateHealthComponentOffsets(0x10, 0x40), "HealthComponent offset guard accepts verified (0x10, 0x40)");
Check(!BountiesWillemPolicy.ValidateHealthComponentOffsets(0x00, 0x40), "HealthComponent offset guard rejects wrong amount offset (counter-example)");
Check(!BountiesWillemPolicy.ValidateHealthComponentOffsets(0x10, 0x38), "HealthComponent offset guard rejects wrong maxAmount offset (counter-example)");
Check(!BountiesWillemPolicy.ValidateHealthComponentOffsets(-1, -1), "HealthComponent offset guard rejects negative offsets (counter-example)");

// ---- 2. Module A: Bounty & Firebomb Catalog Integrity + Counter-Examples --------------------
Check(BountiesWillemPolicy.BountyHunts.Length == 4, "4 bounty hunts configured (3 core + duo bruisers)");
Check(BountiesWillemPolicy.FindHunt("reaper_hammer")?.Targets[0].NpcGuid == 3417361860364166744L, "reaper_hammer GUID exact");
Check(BountiesWillemPolicy.FindHunt("red_knife")?.Targets[0].NpcGuid == 3289768531971344072L, "red_knife GUID exact");
Check(BountiesWillemPolicy.FindHunt("riven_twins_bounty")?.Targets[0].NpcGuid == 2590673275163081814L, "riven_twins_bounty GUID exact");
var duo = BountiesWillemPolicy.FindHunt("duo_bruisers");
Check(duo != null && duo.Targets.Length == 2 &&
      duo.Targets[0].NpcGuid == 1413020988300688551L &&
      duo.Targets[1].NpcGuid == 736523815811086453L, "duo_bruisers spawns both GreatAxe and GreatHammer");
Check(BountiesWillemPolicy.FindHunt("nonexistent") == null, "FindHunt returns null for unknown key (counter-example)");

Check(BountiesWillemPolicy.UnusedFirebombWeapons.Length == 7, "all 7 unused firebomb weapons cataloged");

var allGuids = BountiesWillemPolicy.AllActiveCatalogGuids();
Check(allGuids.All(g => g > 0), "all catalog GUIDs are strictly positive");
Check(!BountiesWillemPolicy.HasDuplicateGuids(allGuids, out _), "all active catalog GUIDs are unique");
Check(allGuids.All(g => !BountiesWillemPolicy.IsKnownStrippedGuid(g)), "zero active catalog GUIDs are in stripped list");

// Counter-examples proving GUID duplicate & stripped detectors actually fail on bad inputs:
Check(BountiesWillemPolicy.HasDuplicateGuids(new[] { 100L, 200L, 100L }, out long dup) && dup == 100L,
    "HasDuplicateGuids catches duplicate GUID (counter-example)");
Check(BountiesWillemPolicy.IsKnownStrippedGuid(1672425703346037864L),
    "IsKnownStrippedGuid catches Willem stripped upgrade activity (counter-example)");
Check(!BountiesWillemPolicy.IsKnownStrippedGuid(BountiesWillemPolicy.NpcWillemGuid),
    "npcWillem itself is not stripped");

// Firebomb offhand override rules:
var reaper = BountiesWillemPolicy.FindHunt("reaper_hammer");
var redKnife = BountiesWillemPolicy.FindHunt("red_knife");
var rivenTwins = BountiesWillemPolicy.FindHunt("riven_twins_bounty");
Check(BountiesWillemPolicy.SupportsFirebombVariant(reaper), "reaper supports firebomb variant");
Check(BountiesWillemPolicy.SupportsFirebombVariant(duo), "duo bruisers support firebomb variant");
Check(!BountiesWillemPolicy.SupportsFirebombVariant(redKnife), "red_knife preserves native crossbow offhand (counter-example)");
Check(!BountiesWillemPolicy.SupportsFirebombVariant(rivenTwins), "riven_twins_bounty generic boss does not swap offhand (counter-example)");

Check(BountiesWillemPolicy.ResolveFirebombOffHandGuid(reaper.Targets[0], true) == 2153780147211191147L,
    "reaper firebomb offhand resolves to enemyNithFirebombData");
Check(BountiesWillemPolicy.ResolveFirebombOffHandGuid(reaper.Targets[0], false) == 0L,
    "reaper firebomb offhand disabled when toggle off");
Check(BountiesWillemPolicy.ResolveFirebombOffHandGuid(redKnife.Targets[0], true) == 0L,
    "red_knife never overwrites native offhand even when toggle on");

// Reward calculation & currency formatting:
Check(BountiesWillemPolicy.CalculateRewardCopper(reaper, false) == 1500, "reaper base reward 1500 copper");
Check(BountiesWillemPolicy.CalculateRewardCopper(reaper, true) == 2000, "reaper firebomb variant reward 2000 copper");
Check(BountiesWillemPolicy.CalculateRewardCopper(redKnife, true) == 1500, "red_knife gets no bogus firebomb bonus");
Check(BountiesWillemPolicy.CalculateRewardCopper(duo, true) == 4500, "duo bruisers firebomb variant reward 4500 copper");
Check(BountiesWillemPolicy.FormatCurrency(1500) == "15 银", "FormatCurrency 1500 -> 15 银");
Check(BountiesWillemPolicy.FormatCurrency(10250) == "1 金 2 银 50 铜", "FormatCurrency 10250 -> 1 金 2 银 50 铜");
Check(BountiesWillemPolicy.FormatCurrency(0) == "0 铜", "FormatCurrency 0 -> 0 铜");

// Spawn offset geometry:
var oneOffset = BountiesWillemPolicy.ComputeSpawnOffsets(1, 6.0, 2.5);
Check(oneOffset.Length == 1 && oneOffset[0].Dx == 0.0 && oneOffset[0].Dz == 6.0, "single target spawns straight ahead");
var twoOffsets = BountiesWillemPolicy.ComputeSpawnOffsets(2, 6.0, 3.0);
Check(twoOffsets.Length == 2 && Math.Abs(twoOffsets[0].Dx - (-1.5)) < 1e-9 && Math.Abs(twoOffsets[1].Dx - 1.5) < 1e-9,
    "duo targets spread symmetrically to avoid overlap");
var clampedOffsets = BountiesWillemPolicy.ComputeSpawnOffsets(1, double.NaN, double.PositiveInfinity);
Check(clampedOffsets.Length == 1 && clampedOffsets[0].Dz == BountiesWillemPolicy.DefaultSpawnDistanceMeters,
    "NaN spawn distance falls back to safe default");
Check(BountiesWillemPolicy.ComputeSpawnOffsets(0, 6.0, 2.5).Length == 0, "zero target count returns empty offsets");

// ActiveHuntTracker lifecycle (multi-target survival, once-only reward, reset):
var tracker = new ActiveHuntTracker();
tracker.Start(duo, firebombVariant: true, new[]
{
    (101UL, "npcDuoBossBruiserGreatAxe", 1413020988300688551L),
    (102UL, "npcDuoBossBruiserGreatHammer", 736523815811086453L),
});
Check(tracker.TotalTargets == 2 && tracker.DefeatedCount == 0 && !tracker.Completed, "tracker starts with 2 live targets");
Check(tracker.ContainsEntity(101UL) && tracker.ContainsEntity(102UL) && !tracker.ContainsEntity(999UL), "tracker tracks spawned entity ids");

int r1 = tracker.UpdateTargets(id => id == 101UL ? (true, 0.0, 500.0) : (true, 250.0, 500.0));
Check(r1 == 0 && tracker.DefeatedCount == 1 && !tracker.Completed, "killing 1 of 2 duo targets does not complete hunt");

var culled = new ActiveHuntTracker();
culled.Start(reaper, false, new[] { (9UL, "one", reaper.Targets[0].NpcGuid) });
Check(culled.UpdateTargets(_ => (false, 0.0, 1.0)) == 0 && !culled.RewardGranted && !culled.Completed, "culled target is not a kill");
Check(tracker.UpdateTargets(_ => (true, 0.0, 0.0)) == 0 && tracker.DefeatedCount == 1, "invalid HP cannot confirm a death");
int r2 = tracker.UpdateTargets(id => (true, 0.0, 500.0));
Check(!tracker.RewardGranted && !tracker.ConfirmGrant(r2,0) && !tracker.ConfirmGrant(r2,1), "zero and partial grants do not consume reward");
Check(tracker.ConfirmGrant(r2,r2) && !tracker.ConfirmGrant(r2,r2), "only exact payment commits once");
Check(r2 == 4500 && tracker.DefeatedCount == 2 && tracker.Completed && tracker.RewardGranted,
    "killing final target completes hunt and returns exact reward once");

int r3 = tracker.UpdateTargets(id => (false, 0.0, 500.0));
Check(r3 == 0, "subsequent ticks never grant duplicate reward (counter-example)");

tracker.Reset();
Check(tracker.ActiveHunt == null && tracker.TotalTargets == 0 && !tracker.ContainsEntity(101UL), "tracker reset clears state");

// ---- 3. Module B: 6-Tier Housing Comfort Pure Math (matching 0x05C86920) --------------------
Check(BountiesWillemPolicy.ComfortGrades.Length == 6, "6 comfort grades configured");
Check(BountiesWillemPolicy.ComfortCategories.Length == 8, "8 comfort categories configured");

// Grade threshold boundary matrix:
var gradeBoundaryCases = new[]
{
    (Score: 0, Expected: "bare", Next: "basic", Delta: 25),
    (Score: 24, Expected: "bare", Next: "basic", Delta: 1),
    (Score: 25, Expected: "basic", Next: "comfortable", Delta: 25),
    (Score: 49, Expected: "basic", Next: "comfortable", Delta: 1),
    (Score: 50, Expected: "comfortable", Next: "cozy", Delta: 50),
    (Score: 99, Expected: "comfortable", Next: "cozy", Delta: 1),
    (Score: 100, Expected: "cozy", Next: "luxurious", Delta: 50),
    (Score: 149, Expected: "cozy", Next: "luxurious", Delta: 1),
    (Score: 150, Expected: "luxurious", Next: "opulent", Delta: 100),
    (Score: 249, Expected: "luxurious", Next: "opulent", Delta: 1),
    (Score: 250, Expected: "opulent", Next: (string)null, Delta: 0),
    (Score: 600, Expected: "opulent", Next: (string)null, Delta: 0),
};
foreach (var c in gradeBoundaryCases)
{
    var g = BountiesWillemPolicy.ResolveComfortGrade(c.Score);
    var n = BountiesWillemPolicy.ResolveNextComfortGrade(c.Score);
    int delta = n != null ? n.MinComfortScore - c.Score : 0;
    Check(g != null && g.AssetName == c.Expected && n?.AssetName == c.Next && delta == c.Delta,
        $"comfort grade boundary score={c.Score} -> {c.Expected} (next={c.Next ?? "MAX"}, delta={c.Delta})");
}
Check(BountiesWillemPolicy.ResolveComfortGrade(-1) == null, "negative score below bare returns null (counter-example)");

// All 6 RestedBonus GUIDs map cleanly:
foreach (var g in BountiesWillemPolicy.ComfortGrades)
    Check(BountiesWillemPolicy.FindGradeByRestedBonusGuid(g.RestedBonusGuid)?.AssetName == g.AssetName,
        $"RestedBonus GUID resolves to {g.AssetName}");
Check(BountiesWillemPolicy.FindGradeByRestedBonusGuid(999999L) == null, "unknown RestedBonus GUID returns null (counter-example)");

// Exact 70% retention duplicate decay test: 4 copies of ComfortValue=100, category=1 (Bedding), tier=0
// Copy 1: 100*100/100 = 100; next = 70
// Copy 2: 70*100/100  = 70;  next = 49
// Copy 3: 49*100/100  = 49;  next = 34
// Copy 4: 34*100/100  = 34;  next = 23
// Base = 253, CategoriesFilled = 1 (5% -> 12), UniqueTypes = 1 (1% -> 2), Tier = 0 -> Final = 267 (Opulent!)
var dupItems = new[]
{
    new PlacedFurnitureSample(1001, 100, 1, 0),
    new PlacedFurnitureSample(1001, 100, 1, 0),
    new PlacedFurnitureSample(1001, 100, 1, 0),
    new PlacedFurnitureSample(1001, 100, 1, 0),
};
var dupCalc = BountiesWillemPolicy.CalculateComfort(dupItems);
Check(dupCalc.BaseScore == 253, $"70% decay BaseScore=253 (got {dupCalc.BaseScore})");
Check(dupCalc.CategoryVarietyBonus == 12, $"1 category +5% of 253 = 12 (got {dupCalc.CategoryVarietyBonus})");
Check(dupCalc.ItemVarietyBonus == 2, $"1 unique type +1% of 253 = 2 (got {dupCalc.ItemVarietyBonus})");
Check(dupCalc.TierBonus == 0, $"tier 0 bonus = 0 (got {dupCalc.TierBonus})");
Check(dupCalc.FinalComfortScore == 267, $"FinalComfortScore = 267 (got {dupCalc.FinalComfortScore})");
Check(dupCalc.ItemsPlaced == 4 && dupCalc.UniqueItemTypes == 1 && dupCalc.CategoriesFilled == 1 && dupCalc.CountsByCategory[1] == 4,
    "duplicate furniture counts & category bucket exact");

// Minimum +1 contribution floor when mult > 0 and comfortValue = 1:
// Copy 1: 100*1/100 = 1, next=70
// Copy 2: 70*1/100 = 0 -> floored to 1! next=49
var floorCalc = BountiesWillemPolicy.CalculateComfort(new[]
{
    new PlacedFurnitureSample(2001, 1, 2, 0),
    new PlacedFurnitureSample(2001, 1, 2, 0),
});
Check(floorCalc.BaseScore == 2, $"native +1 floor for small duplicate item gives BaseScore=2 (got {floorCalc.BaseScore})");

// 8-category full diversity + tier bonus (8 unique items across categories 1..8, each value=10, tier=2):
// Base = 80
// CategoryVariety = 8 * 5 * 80 / 100 = 32
// ItemVariety = 8 * 1 * 80 / 100 = 6
// TierBonus = (8 * 2) * 1 * 80 / 100 = 12
// Final = 80 + 32 + 6 + 12 = 130 (Cozy, 20 points to Luxurious)
var diverseItems = Enumerable.Range(1, 8)
    .Select(cat => new PlacedFurnitureSample(3000 + cat, 10, cat, 2))
    .ToArray();
var diverseSummary = BountiesWillemPolicy.BuildComfortSummary(diverseItems);
Check(diverseSummary.Breakdown.BaseScore == 80 &&
      diverseSummary.Breakdown.CategoriesFilled == 8 &&
      diverseSummary.Breakdown.CategoryVarietyBonus == 32 &&
      diverseSummary.Breakdown.ItemVarietyBonus == 6 &&
      diverseSummary.Breakdown.TierBonus == 12 &&
      diverseSummary.Breakdown.FinalComfortScore == 130,
    $"8-category diversity + tier math exact (final={diverseSummary.Breakdown.FinalComfortScore})");
Check(diverseSummary.CurrentGrade.AssetName == "cozy" &&
      diverseSummary.NextGrade.AssetName == "luxurious" &&
      diverseSummary.PointsToNextGrade == 20 &&
      !diverseSummary.IsMaxGrade,
    "8-category summary resolves Cozy -> Luxurious (delta 20)");

// Counter-example: zero-comfort items are ignored by native loop (ComfortValue == 0 skipped):
var zeroItemCalc = BountiesWillemPolicy.CalculateComfort(new[]
{
    new PlacedFurnitureSample(4001, 0, 5, 3),
    new PlacedFurnitureSample(4002, 0, 6, 3),
});
Check(zeroItemCalc.ItemsPlaced == 0 && zeroItemCalc.FinalComfortScore == 0 && zeroItemCalc.CategoriesFilled == 0,
    "zero-comfort items do not count toward placed items or categories (counter-example)");

// MaxEffectiveCopiesPerType cap when > 0:
var cappedCfg = BountiesWillemPolicy.VanillaComfortConfig with { MaxEffectiveCopiesPerType = 2 };
var cappedCalc = BountiesWillemPolicy.CalculateComfort(dupItems, cappedCfg);
Check(cappedCalc.BaseScore == 170 && cappedCalc.ItemsPlaced == 4,
    $"MaxEffectiveCopiesPerType=2 caps contribution at 100+70=170 (got {cappedCalc.BaseScore})");

// ---- 4. Module C: Willem Audit & Degradation Logic ------------------------------------------
Check(BountiesWillemPolicy.WillemStrippedVendorActivityGuids.Length == 4, "4 stripped Willem vendor activities documented");
Check(BountiesWillemPolicy.WillemEmptyLootSourceGuids.Length == 3, "3 empty L4-L6 Willem loot sources documented");
Check(BountiesWillemPolicy.EvaluateWillemMode(true, true, true) == WillemMode.SafeShowcaseNpc,
    "EvaluateWillemMode selects SafeShowcaseNpc when Quantum NPC + View exist");
Check(BountiesWillemPolicy.EvaluateWillemMode(false, false, true) == WillemMode.VisualPrefabOnly,
    "EvaluateWillemMode degrades to VisualPrefabOnly when Quantum NPC unavailable");
Check(BountiesWillemPolicy.EvaluateWillemMode(false, false, false) == WillemMode.DegradedReadOnly,
    "EvaluateWillemMode degrades to DegradedReadOnly when no assets available");
Check(BountiesWillemPolicy.ResolveWillemNpcGuid(WillemVariant.SacramentFarmer) == 3714152329710136714L,
    "SacramentFarmer variant maps to npcWillem");
Check(BountiesWillemPolicy.ResolveWillemNpcGuid(WillemVariant.Sewers) == 4145681555758573294L,
    "Sewers variant maps to npcWillemSewers");

// ---- 5. Hotkey Edge-Trigger & Cooldown Gate State Machines ----------------------------------
var edge = new HotkeyEdgeDetector();
Check(!edge.Update(true, false), "Ctrl alone does not trigger");
Check(!edge.Update(false, true), "F11 alone does not trigger");
Check(edge.Update(true, true), "Ctrl+F11 rising edge triggers once");
Check(!edge.Update(true, true), "holding Ctrl+F11 does not repeat-trigger");
Check(!edge.Update(true, true), "still holding Ctrl+F11 stays suppressed");
Check(!edge.Update(true, false), "releasing F11 re-arms without firing");
Check(edge.Update(true, true), "pressing F11 again while holding Ctrl fires second rising edge");
Check(!edge.Update(false, true), "releasing Ctrl re-arms without firing");
Check(edge.Update(true, true), "pressing Ctrl again while holding F11 fires third rising edge");

var cd = new CooldownGate(2.0);
Check(cd.TryAcquire(10.0), "first action acquires immediately");
Check(!cd.TryAcquire(10.5), "action during cooldown rejected");
Check(Math.Abs(cd.RemainingSeconds(10.5) - 1.5) < 1e-9, "remaining cooldown reported accurately");
Check(!cd.TryAcquire(11.99), "action just before cooldown end rejected");
Check(cd.TryAcquire(12.0), "action at exact cooldown boundary allowed");
Check(!cd.TryAcquire(double.NaN), "NaN timestamp rejected (counter-example)");
Check(!cd.TryAcquire(-5.0), "negative timestamp rejected (counter-example)");
cd.Reset();
Check(cd.TryAcquire(0.0), "Reset allows immediate acquire");

var partial = new ActiveHuntTracker();
partial.Start(duo,false,new[] { (1UL,"first",duo.Targets[0].NpcGuid) });
Check(partial.ActiveHunt == null && partial.UpdateTargets(_ => (true,0,10)) == 0, "partial duo cannot open a contract");
partial.Start(duo,false,new[] { (1UL,"first",1L),(1UL,"duplicate",2L) });
Check(partial.ActiveHunt == null, "two registrations of one target do not make a duo");
Check(culled.Lost && culled.DefeatedCount == 0 && culled.UpdateTargets(_ => (true,0,100)) == 0, "unloaded target cannot later become a reward");
var issued = new SessionBinding(3,17);
Check(issued.Accepts(new(3,17)), "same verified session and hero");
Check(!issued.Accepts(null) && !issued.Accepts(new(4,17)) && !issued.Accepts(new(3,18)), "unknown, reused raw, and rebound hero denied");
Check(!new SessionBinding(0,17).Accepts(new(0,17)) && !new SessionBinding(3,0).Accepts(new(3,0)), "no implicit initial session or unbound hero");
var owned = new OwnedEntities(); var order = new List<ulong>(); int errors=0;
owned.Add(1); owned.Add(2); owned.Add(2); owned.Add(0);
owned.Cleanup(raw => {order.Add(raw); return raw==2 ? throw new Exception("injected") : false;}, _ => ++errors);
Check(order.SequenceEqual(new ulong[]{2,1}) && errors==1 && owned.Count==2, "reverse rollback retains failed and pending destroys and continues");
owned.Cleanup(raw=>raw==2,_=>++errors);
Check(owned.Count==1 && owned.Contains(1) && !owned.Contains(2), "release only after disappearance confirmed");
var gates = new FaultGate(); var log = new List<string>();
for(int i=0;i<4;i++) gates.Fail("site",new Exception("bad"),log.Add);
gates.Success();gates.Fail("site",new Exception("again"),log.Add);
Check(!gates.Disabled && log.Count==1, "one success breaks streak without resetting log budget");
for(int i=0;i<1800;i++) gates.Fail("site",new Exception(),log.Add);
Check(gates.Disabled && log.Count==2 && log.Last().Contains("suppressed="), "bounded gate emits one disabled summary");
gates.Reset(); Check(!gates.Disabled,"new world resets fault budget");
edge.Suspend(); Check(!edge.Update(false,true) && !edge.Update(true,true),"regaining focus with F11 held cannot toggle");
Check(!edge.Update(true,false) && edge.Update(true,true),"fresh press after focus change works");
Check(BountiesWillemPolicy.Hooks.Length==3,"3 owned Harmony contracts; no extra detour");

Console.WriteLine($"BountiesWillemTests: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
