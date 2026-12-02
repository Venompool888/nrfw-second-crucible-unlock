using System;
using System.Collections.Generic;
using System.Linq;
using Allies;

namespace AlliesTests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static void Check(bool condition, string name)
        {
            if (condition)
            {
                _passed++;
            }
            else
            {
                _failed++;
                Console.WriteLine("FAIL: " + name);
            }
        }

        private static int Main()
        {
            TestGuidsUniqueAndNonZero();
            TestClampingAndCapacity();
            TestFriendlyFireRules();
            TestEnemyBrawlRules();
            TestFormationRingCoordinates();
            TestComboKeyEdgeDetector();
            TestSessionSafetyAndLanding();

            Console.WriteLine($"AlliesTests: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestGuidsUniqueAndNonZero()
        {
            Check(AlliesPolicy.Version == "0.1.0-t073.1", "AlliesPolicy.Version == 0.1.0-t073.1");
            Check(AlliesPolicy.CombatAllies.Length == 9, "9 verified combat allies defined");
            Check(AlliesPolicy.CombatAllies.Count(a => a.IsPrimaryPanelSlot) == 6, "6 primary panel combat allies");
            Check(AlliesPolicy.CombatAllies.Count(a => !a.IsPrimaryPanelSlot) == 3, "3 prologue combat crew allies");
            Check(AlliesPolicy.CombatAllies.Count(a => a.OriginalTeamGuid == AlliesPolicy.TeamDataPlayers) == 6, "6 allies originate in teamDataPlayers");
            Check(AlliesPolicy.CombatAllies.Count(a => a.OriginalTeamGuid == AlliesPolicy.TeamDataPlayersNoFF) == 3, "3 allies originate in teamDataPlayersNoFF");
            Check(AlliesPolicy.PetDogs.Length == 5, "5 pet dog variants defined");
            Check(AlliesPolicy.PetInteractions.Length == 4, "4 pet interaction actions defined");
            Check(AlliesPolicy.TeamGuids.Length == 6, "6 team GUIDs registered");

            var allGuids = new List<long>();
            foreach (var g in AlliesPolicy.TeamGuids) allGuids.Add(g);
            foreach (var a in AlliesPolicy.CombatAllies) allGuids.Add(a.NpcGuid);
            foreach (var p in AlliesPolicy.PetDogs) allGuids.Add(p.NpcGuid);
            foreach (var act in AlliesPolicy.PetInteractions) allGuids.Add(act.ActionGuid);
            allGuids.Add(AlliesPolicy.DogPetFollowingController);
            allGuids.Add(AlliesPolicy.LaraFollowingController);
            allGuids.Add(AlliesPolicy.PetDogStatusModifierA);
            allGuids.Add(AlliesPolicy.PetDogInteractionData);
            allGuids.Add(AlliesPolicy.NpcSantaGuid);

            Check(AlliesPolicy.ResolvePetInteractionActionGuid(PetInteractionKind.KennelIn) == 1742406893802305024L, "KennelIn GUID exact");
            Check(AlliesPolicy.ResolvePetInteractionActionGuid(PetInteractionKind.KennelLoop) == 163167433081725797L, "KennelLoop GUID exact");
            Check(AlliesPolicy.ResolvePetInteractionActionGuid(PetInteractionKind.GrabPlayer) == 2043186905576293308L, "GrabPlayer GUID exact");
            Check(AlliesPolicy.ResolvePetInteractionActionGuid(PetInteractionKind.AttentionSeeking) == 1226439831564804602L, "AttentionSeeking GUID exact");
            Check(AlliesPolicy.ResolvePetInteractionActionGuid((PetInteractionKind)999) == 0L, "counterexample: invalid PetInteractionKind returns 0");
            Check(AlliesPolicy.TryFindPetInteractionByKey("grab_player", out var grab) && grab.ActionGuid == 2043186905576293308L, "TryFindPetInteractionByKey resolves grab_player");
            Check(!AlliesPolicy.TryFindPetInteractionByKey("unknown_action", out _), "counterexample: unknown interaction key rejected");

            Check(allGuids.All(g => g > 0), "all registered ally, pet, team, and buff GUIDs are strictly positive");
            Check(allGuids.Distinct().Count() == allGuids.Count, "all registered GUIDs are globally unique (0 collisions)");

            // Verify key lookups & counterexamples
            Check(AlliesPolicy.TryFindAllyByKey("hammer", out var hammer) && hammer.NpcGuid == 4498834536184864268L, "lookup hammer GUID");
            Check(AlliesPolicy.TryFindAllyByKey("VIP", out var vip) && vip.NpcGuid == 906541487132634291L && vip.IsVip, "lookup vip case-insensitive");
            Check(AlliesPolicy.TryFindAllyByKey("reed", out var reed) && reed.NpcGuid == 1488137972118131319L, "lookup reed GUID");
            Check(AlliesPolicy.TryFindAllyByKey("crew_helmsman", out var helm) && helm.NpcGuid == 2223537795121037831L, "lookup prologue helmsman");
            Check(!AlliesPolicy.TryFindAllyByKey("", out _), "counterexample: empty ally key fails lookup");
            Check(!AlliesPolicy.TryFindAllyByKey("nonexistent_npc", out _), "counterexample: unknown ally key fails lookup");

            Check(AlliesPolicy.TryFindPetByKey("dog_a", out var dogA) && dogA.NpcGuid == 14703113214825643L, "lookup dog_a GUID");
            Check(!AlliesPolicy.TryFindPetByKey("cat_z", out _), "counterexample: unknown pet key fails lookup");
            Check(AlliesPolicy.PetDogBuffDurationSeconds == 180, "pet dog buff duration is 180s");
            Check(AlliesPolicy.PetDogStatusModifierA == 174921762868256452L, "petDogStatusModifierA exact GUID");
            Check(AlliesPolicy.DogPetFollowingController == 1609711919497565821L, "dogPetA_FollowingRequestAiControllerData exact GUID");
            Check(AlliesPolicy.TeamDataEnemiesFriendlyFire == 3827070530303171926L, "teamDataEnemiesFriendlyFire exact GUID");
        }

        private static void TestClampingAndCapacity()
        {
            Check(AlliesPolicy.ClampMaxAllies(-10) == AlliesPolicy.MinMaxAllies, "clamp negative max allies to min");
            Check(AlliesPolicy.ClampMaxAllies(0) == AlliesPolicy.MinMaxAllies, "clamp zero max allies to min");
            Check(AlliesPolicy.ClampMaxAllies(3) == 3, "keep default max allies 3");
            Check(AlliesPolicy.ClampMaxAllies(99) == AlliesPolicy.MaxMaxAllies, "clamp excessive max allies to max");

            Check(AlliesPolicy.ClampMaxPets(0) == AlliesPolicy.MinMaxPets, "clamp zero max pets to min");
            Check(AlliesPolicy.ClampMaxPets(5) == AlliesPolicy.MaxMaxPets, "clamp excessive max pets to max");

            Check(Math.Abs(AlliesPolicy.ClampFormationRadius(0.1f) - AlliesPolicy.MinFormationRadius) < 1e-5f, "clamp tiny formation radius");
            Check(Math.Abs(AlliesPolicy.ClampFormationRadius(50f) - AlliesPolicy.MaxFormationRadius) < 1e-5f, "clamp huge formation radius");
            Check(Math.Abs(AlliesPolicy.ClampFormationRadius(float.NaN) - AlliesPolicy.DefaultFormationRadius) < 1e-5f, "counterexample: NaN radius falls back to default");

            Check(Math.Abs(AlliesPolicy.ClampTeleportDistance(1f) - AlliesPolicy.MinTeleportDistance) < 1e-5f, "clamp tiny teleport distance");
            Check(Math.Abs(AlliesPolicy.ClampTeleportDistance(999f) - AlliesPolicy.MaxTeleportDistance) < 1e-5f, "clamp huge teleport distance");
            Check(Math.Abs(AlliesPolicy.ClampTeleportDistance(float.PositiveInfinity) - AlliesPolicy.DefaultTeleportDistance) < 1e-5f, "counterexample: Inf teleport distance falls back");

            Check(AlliesPolicy.CanSpawnMore(0, 3), "can spawn when 0/3");
            Check(AlliesPolicy.CanSpawnMore(2, 3), "can spawn when 2/3");
            Check(!AlliesPolicy.CanSpawnMore(3, 3), "counterexample: cannot spawn when at cap 3/3");
            Check(!AlliesPolicy.CanSpawnMore(5, 3), "counterexample: cannot spawn when above cap");
            Check(!AlliesPolicy.CanSpawnMore(-1, 3), "counterexample: negative active count rejected");
        }

        private static void TestFriendlyFireRules()
        {
            // Must block all player <-> companion and companion <-> companion damage
            Check(AlliesPolicy.ShouldBlockFriendlyDamage(true, false, false, true), "block player -> companion");
            Check(AlliesPolicy.ShouldBlockFriendlyDamage(false, true, true, false), "block companion -> player");
            Check(AlliesPolicy.ShouldBlockFriendlyDamage(false, true, false, true), "block companion -> companion");

            // Counterexamples: must NEVER block enemy combat or player-vs-player
            Check(!AlliesPolicy.ShouldBlockFriendlyDamage(true, false, false, false), "counterexample: allow player -> enemy");
            Check(!AlliesPolicy.ShouldBlockFriendlyDamage(false, false, true, false), "counterexample: allow enemy -> player");
            Check(!AlliesPolicy.ShouldBlockFriendlyDamage(false, true, false, false), "counterexample: allow companion -> enemy");
            Check(!AlliesPolicy.ShouldBlockFriendlyDamage(false, false, false, true), "counterexample: allow enemy -> companion");
            Check(!AlliesPolicy.ShouldBlockFriendlyDamage(true, false, true, false), "counterexample: do not alter player -> player PvP");
            Check(!AlliesPolicy.ShouldBlockFriendlyDamage(false, false, false, false), "counterexample: allow enemy -> enemy");

            // AreAllies team check mirrors the same pair rules
            Check(AlliesPolicy.ShouldForceAlliedTeamCheck(true, false, false, true), "AreAllies true for player + companion");
            Check(AlliesPolicy.ShouldForceAlliedTeamCheck(false, true, false, true), "AreAllies true for companion + companion");
            Check(!AlliesPolicy.ShouldForceAlliedTeamCheck(false, true, false, false), "counterexample: AreAllies false for companion + enemy");
            Check(!AlliesPolicy.ShouldForceAlliedTeamCheck(true, false, true, false), "counterexample: AreAllies untouched for player + player");
        }

        private static void TestEnemyBrawlRules()
        {
            Check(AlliesPolicy.ShouldConvertEnemyToFriendlyFire(true, true, false, false, AlliesPolicy.TeamDataEnemies),
                "convert regular enemy when brawl enabled in offline singleplayer");
            // Counterexamples
            Check(!AlliesPolicy.ShouldConvertEnemyToFriendlyFire(false, true, false, false, AlliesPolicy.TeamDataEnemies),
                "counterexample: do not convert when brawl disabled");
            Check(!AlliesPolicy.ShouldConvertEnemyToFriendlyFire(true, false, false, false, AlliesPolicy.TeamDataEnemies),
                "counterexample: do not convert in online/multiplayer session");
            Check(!AlliesPolicy.ShouldConvertEnemyToFriendlyFire(true, true, true, false, AlliesPolicy.TeamDataEnemies),
                "counterexample: never convert hero");
            Check(!AlliesPolicy.ShouldConvertEnemyToFriendlyFire(true, true, false, true, AlliesPolicy.TeamDataEnemies),
                "counterexample: never convert tracked companion");
            Check(!AlliesPolicy.ShouldConvertEnemyToFriendlyFire(true, true, false, false, AlliesPolicy.TeamDataPlayersNoFF),
                "counterexample: never convert non-enemy team");

            Check(AlliesPolicy.ShouldRestoreEnemyFromFriendlyFire(false, true, AlliesPolicy.TeamDataEnemiesFriendlyFire),
                "restore converted enemy when brawl disabled");
            Check(!AlliesPolicy.ShouldRestoreEnemyFromFriendlyFire(true, true, AlliesPolicy.TeamDataEnemiesFriendlyFire),
                "counterexample: do not restore while brawl still enabled");
            Check(!AlliesPolicy.ShouldRestoreEnemyFromFriendlyFire(false, false, AlliesPolicy.TeamDataEnemiesFriendlyFire),
                "counterexample: do not restore enemy not converted by plugin");
        }

        private static void TestFormationRingCoordinates()
        {
            const double radius = 3.0;
            const double yaw = 0.75;
            var points = new List<(double X, double Z)>();
            for (int i = 0; i < 4; i++)
            {
                var pt = AlliesPolicy.ComputeFormationOffset(i, 4, radius, yaw);
                double dist = Math.Sqrt(pt.OffsetX * pt.OffsetX + pt.OffsetZ * pt.OffsetZ);
                Check(Math.Abs(dist - radius) < 1e-6, $"formation slot {i}/4 lies on circle r={radius}");
                points.Add(pt);
            }

            // All 4 slots must be pairwise distinct and separated by at least sqrt(2)*r
            for (int i = 0; i < points.Count; i++)
            {
                for (int j = i + 1; j < points.Count; j++)
                {
                    double dx = points[i].X - points[j].X;
                    double dz = points[i].Z - points[j].Z;
                    double sep = Math.Sqrt(dx * dx + dz * dz);
                    Check(sep > radius * 1.4, $"formation slots {i} and {j} do not overlap");
                }
            }

            // Pet offset lies on its configured radius
            var pet = AlliesPolicy.ComputePetOffset(1.8, yaw);
            double petDist = Math.Sqrt(pet.OffsetX * pet.OffsetX + pet.OffsetZ * pet.OffsetZ);
            Check(Math.Abs(petDist - 1.8) < 1e-6, "pet offset lies on expected radius");

            // Counterexamples: invalid inputs produce (0, 0) rather than NaN
            var zeroSlots = AlliesPolicy.ComputeFormationOffset(0, 0, radius, yaw);
            Check(zeroSlots.OffsetX == 0.0 && zeroSlots.OffsetZ == 0.0, "counterexample: 0 total slots returns origin");
            var negRadius = AlliesPolicy.ComputeFormationOffset(0, 3, -2.0, yaw);
            Check(negRadius.OffsetX == 0.0 && negRadius.OffsetZ == 0.0, "counterexample: negative radius returns origin");
            var nanYaw = AlliesPolicy.ComputeFormationOffset(0, 3, radius, double.NaN);
            Check(!double.IsNaN(nanYaw.OffsetX) && !double.IsNaN(nanYaw.OffsetZ), "counterexample: NaN yaw sanitized");
        }

        private static void TestComboKeyEdgeDetector()
        {
            var detector = new ComboKeyEdgeDetector();

            // Holding Ctrl then tapping F7 fires exactly once
            Check(!detector.Update(modifierDown: true, triggerDown: false), "Ctrl alone does not fire");
            Check(detector.Update(modifierDown: true, triggerDown: true), "Ctrl+F7 rising edge fires");
            Check(!detector.Update(modifierDown: true, triggerDown: true), "counterexample: holding Ctrl+F7 does not repeat");
            Check(!detector.Update(modifierDown: true, triggerDown: false), "releasing F7 while holding Ctrl does not fire");
            Check(detector.Update(modifierDown: true, triggerDown: true), "second F7 tap while holding Ctrl fires again");
            Check(!detector.Update(modifierDown: false, triggerDown: false), "releasing both does not fire");

            // Counterexample: pressing F7 alone without Ctrl never fires, and pressing Ctrl later while F7 is held does not fire
            Check(!detector.Update(modifierDown: false, triggerDown: true), "counterexample: F7 alone without Ctrl does not fire");
            Check(!detector.Update(modifierDown: true, triggerDown: true), "counterexample: pressing Ctrl while F7 already held does not fire");

            // Reset clears latch
            detector.Reset();
            Check(detector.Update(modifierDown: true, triggerDown: true), "after Reset, Ctrl+F7 fires on next press");
        }

        private static void TestSessionSafetyAndLanding()
        {
            Check(AlliesPolicy.ShouldAllowWriteOperations(true, true), "allow writes only when build guard ok and offline");
            // Counterexamples: fail-closed on every unsafe condition
            Check(!AlliesPolicy.ShouldAllowWriteOperations(false, true), "counterexample: block writes when build guard fails");
            Check(!AlliesPolicy.ShouldAllowWriteOperations(true, false), "counterexample: block writes in online session");
            Check(!AlliesPolicy.ShouldAllowWriteOperations(true, null), "counterexample: block writes while session offline state unknown");

            long heroY = 10L * AlliesPolicy.FpOne;
            Check(AlliesPolicy.IsSafeLandingHeight(heroY + AlliesPolicy.FpOne, heroY), "landing within +1m is safe");
            Check(AlliesPolicy.IsSafeLandingHeight(heroY - 2L * AlliesPolicy.FpOne, heroY), "landing within -2m is safe");
            Check(!AlliesPolicy.IsSafeLandingHeight(heroY - 4L * AlliesPolicy.FpOne, heroY), "counterexample: landing 4m below hero rejected");
            Check(!AlliesPolicy.IsSafeLandingHeight(heroY + 4L * AlliesPolicy.FpOne, heroY), "counterexample: landing 4m above hero rejected");
        }
    }
}
