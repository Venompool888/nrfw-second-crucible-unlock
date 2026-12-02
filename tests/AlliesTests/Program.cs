extern alias peer;
using Peer = peer::Nrfw.NativeDetourCoordinator;
using System.Threading;
using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Allies;
using Nrfw;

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
            Check(AlliesPolicy.Version == "0.1.0-combo.20261203-1", "T-102 release");
            TestRuntimePolicy();
            TestNativeDetourCoordinator();

            Console.WriteLine($"AlliesTests: {_passed} passed, {_failed} failed.");
            return _failed == 0 ? 0 : 1;
        }

        private static void TestRuntimePolicy()
        {
            var index = new BrawlIndex(16);
            index.Add(0,0); index.Add(0,16);
            Check(index.Nearest(0)==-1,"ignore self and exact aggro boundary");
            index.Add(-1,-1); index.Add(1,1);
            Check(index.Nearest(0)==2,"neighbor cell tie retains scan order");
            index.Clear(); index.Add(0,0); Check(index.Nearest(0)==-1,"cleared grid retains no stale target");
            var a = new CommandOwner(1, 11);
            Check(a.Allows(a,true,true), "verified offline owner");
            Check(!a.Allows(new(2,11),true,true) && !a.Allows(new(1,12),true,true), "session and role both match");
            Check(!a.Allows(a,false,true) && !a.Allows(a,true,false) && !default(CommandOwner).Allows(default,true,true), "unknown never writes");
            var faults = new CallbackFaults(); var ex = new InvalidOperationException("fault");
            Check(faults.Failure("follow",ex).Contains(ex.ToString()), "first failure includes exception");
            for(int i=0;i<1000;i++) { faults.Success("follow"); faults.Failure("follow",ex); }
            Check(!faults.Disabled("follow"), "isolated failures never disable");
            for(int i=0;i<6;i++) faults.Failure("follow",ex);
            Check(faults.Failure("follow",ex).Contains("DISABLED suppressed=") && faults.Disabled("follow") && !faults.Disabled("brawl"), "eight successive failures disable only one site");
            faults.Success("follow"); Check(faults.Disabled("follow"), "disabled until session reset");
            faults.Reset(); Check(!faults.Disabled("follow"), "new session clears breaker");
        }

        private static void TestGuidsUniqueAndNonZero()
        {
            Check(AlliesPolicy.CombatAllies.Length == 9, "9 verified combat allies defined");
            Check(AlliesPolicy.CombatAllies.Count(a => a.IsPrimaryPanelSlot) == 6, "6 primary panel combat allies");
            Check(AlliesPolicy.CombatAllies.Count(a => !a.IsPrimaryPanelSlot) == 3, "3 prologue combat crew allies");
            Check(AlliesPolicy.CombatAllies.Count(a => a.OriginalTeamGuid == AlliesPolicy.TeamDataPlayers) == 6, "6 allies originate in teamDataPlayers");
            Check(AlliesPolicy.CombatAllies.Count(a => a.OriginalTeamGuid == AlliesPolicy.TeamDataPlayersNoFF) == 3, "3 allies originate in teamDataPlayersNoFF");
            Check(AlliesPolicy.PetDogs.Length == 5, "5 pet dog variants defined");
            Check(AlliesPolicy.TeamGuids.Length == 6, "6 team GUIDs registered");

            var allGuids = new List<long>();
            foreach (var g in AlliesPolicy.TeamGuids) allGuids.Add(g);
            foreach (var a in AlliesPolicy.CombatAllies) allGuids.Add(a.NpcGuid);
            foreach (var p in AlliesPolicy.PetDogs) allGuids.Add(p.NpcGuid);
            allGuids.Add(AlliesPolicy.DogPetFollowingController);
            allGuids.Add(AlliesPolicy.LaraFollowingController);
            allGuids.Add(AlliesPolicy.PetDogStatusModifierA);
            allGuids.Add(AlliesPolicy.PetDogInteractionData);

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

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FakeResolveNative(IntPtr frame, IntPtr damage, IntPtr response, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte FakeResolveFilter(IntPtr frame, IntPtr damage, IntPtr response, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void FakeProjectileNative(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte FakeProjectileFilter(IntPtr self, IntPtr frame, ulong projectile, ulong receiver,
            IntPtr hitPosition, IntPtr hitNormal, IntPtr method);

        private static void TestNativeDetourCoordinator()
        {
            const string regKey = "NRFW.Test.NativeDetourCoordinator.v1";
            var resolveTarget = new IntPtr(0x12345000L);
            var impactTarget = new IntPtr(0x12346000L);

            var trace = new List<string>();
            int blockMode = 0; // 0 = pass-through, 1 = filterA blocks, 2 = filterB blocks

            FakeResolveNative origResolve = (f, d, r, m) => trace.Add($"origResolve({f},{d},{r},{m})");
            FakeResolveFilter filterA = (f, d, r, m) =>
            {
                trace.Add("filterA");
                return (byte)(blockMode == 1 ? 1 : 0);
            };
            using var entered = new ManualResetEventSlim();
            using var resume = new ManualResetEventSlim();
            FakeResolveFilter filterB = (f, d, r, m) =>
            {
                trace.Add("filterB");
                if (blockMode == 3) { entered.Set(); resume.Wait(TimeSpan.FromSeconds(10)); }
                return (byte)(blockMode == 2 ? 1 : 0);
            };

            IntPtr origResolvePtr = Marshal.GetFunctionPointerForDelegate(origResolve);
            IntPtr filterAPtr = Marshal.GetFunctionPointerForDelegate(filterA);
            IntPtr filterBPtr = Marshal.GetFunctionPointerForDelegate(filterB);

            int primaryInstalls = 0;
            int primaryDetaches = 0;
            IntPtr[][] primaryBox = null;

            // 1. First plugin acquires -> installs single primary hook.
            var acqA = NativeDetourCoordinator.Acquire(
                resolveTarget,
                filterAPtr,
                _ => false,
                box =>
                {
                    primaryInstalls++;
                    primaryBox = box;
                    return (origResolvePtr, () => primaryDetaches++);
                },
                regKey);

            Check(acqA.Kind == NativeDetourCoordinator.AcquireKind.InstalledPrimary, "first acquire installs primary hook");
            Check(acqA.Trampoline == origResolvePtr, "first acquire returns original trampoline");
            Check(primaryInstalls == 1 && primaryDetaches == 0, "exactly 1 native attach on primary acquire");

            // 2. Second plugin acquires on SAME target RVA -> joins shared slot, zero second native attach!
            int secondInstalls = 0;
            var acqB = Peer.Acquire(
                resolveTarget,
                filterBPtr,
                _ => true, // simulates prologue already patched by first plugin's Dobby hook
                box =>
                {
                    secondInstalls++;
                    return (new IntPtr(0x9999), () => { });
                },
                regKey);

            Check(acqB.Kind == Peer.AcquireKind.JoinedExisting, "second acquire joins existing slot instead of double-hooking");
            Check(acqB.Trampoline == origResolvePtr, "second acquire receives primary trampoline");
            Check(secondInstalls == 0 && primaryInstalls == 1, "second acquire never calls installPrimary");

            // Duplicate acquire with same fnPtr is idempotent and does not duplicate filter dispatch.
            var acqBDup = NativeDetourCoordinator.Acquire(
                resolveTarget, filterBPtr, _ => true, _ => (IntPtr.Zero, null), regKey);
            Check(acqBDup.Kind == NativeDetourCoordinator.AcquireKind.JoinedExisting, "duplicate acquire joins cleanly");

            // 3. Pass-through dispatch (e.g., training dummy attack against player): A -> B -> origResolve once.
            blockMode = 0;
            trace.Clear();
            NativeDetourCoordinator.DispatchResolveDamage(
                primaryBox, acqA.Trampoline, new IntPtr(10), new IntPtr(20), new IntPtr(30), new IntPtr(40));
            Check(string.Join("|", trace) == "filterA|filterB|origResolve(10,20,30,40)",
                "pass-through invokes A, B, and single original trampoline without recursion");

            // 4. Short-circuit by filter A skips filter B and original trampoline.
            blockMode = 1;
            trace.Clear();
            NativeDetourCoordinator.DispatchResolveDamage(
                primaryBox, acqA.Trampoline, new IntPtr(1), new IntPtr(2), new IntPtr(3), new IntPtr(4));
            Check(string.Join("|", trace) == "filterA", "filter A block short-circuits B and original");

            // 5. Short-circuit by filter B runs A, stops at B, skips original.
            blockMode = 2;
            trace.Clear();
            NativeDetourCoordinator.DispatchResolveDamage(
                primaryBox, acqA.Trampoline, new IntPtr(1), new IntPtr(2), new IntPtr(3), new IntPtr(4));
            Check(string.Join("|", trace) == "filterA|filterB", "filter B block runs A then stops before original");

            // 6. Primary plugin unloads while secondary stays active -> shared hook MUST stay attached!
            var relA = NativeDetourCoordinator.Release(resolveTarget, filterAPtr, regKey);
            Check(relA == NativeDetourCoordinator.ReleaseKind.RemovedKeptShared, "primary release keeps native hook attached for secondary");
            Check(primaryDetaches == 0, "detach callback not invoked while secondary handler remains");

            blockMode = 0;
            trace.Clear();
            NativeDetourCoordinator.DispatchResolveDamage(
                primaryBox, acqA.Trampoline, new IntPtr(5), new IntPtr(6), new IntPtr(7), new IntPtr(8));
            Check(string.Join("|", trace) == "filterB|origResolve(5,6,7,8)", "remaining secondary handler and trampoline keep running after primary release");

            // Idempotent re-release of A returns NotRegistered without disturbing B.
            Check(NativeDetourCoordinator.Release(resolveTarget, filterAPtr, regKey) == NativeDetourCoordinator.ReleaseKind.NotRegistered,
                "re-release of already removed handler returns NotRegistered");
            Check(primaryDetaches == 0, "idempotent release does not detach active secondary");

            // Hold the last reader between snapshot acquisition and forwarding.
            blockMode = 3;
            trace.Clear();
            var reader = Task.Run(() => NativeDetourCoordinator.DispatchResolveDamage(primaryBox, acqA.Trampoline, default, default, default, default));
            Check(entered.Wait(TimeSpan.FromSeconds(5)), "reader entered last filter");
            var relB = NativeDetourCoordinator.Release(resolveTarget, filterBPtr, regKey);
            Check(relB == NativeDetourCoordinator.ReleaseKind.RemovedKeptShared && primaryDetaches == 0, "no release under active reader");
            resume.Set(); reader.GetAwaiter().GetResult();
            NativeDetourCoordinator.DispatchResolveDamage(primaryBox, acqA.Trampoline, default, default, default, default);
            Check(string.Join("|",trace) == "filterB|origResolve(0,0,0,0)|origResolve(0,0,0,0)" && primaryDetaches == 0, "old reader and empty dispatcher forward once each");
            Check(NativeDetourCoordinator.Release(resolveTarget, filterBPtr, regKey) == NativeDetourCoordinator.ReleaseKind.NotRegistered, "empty slot survives duplicate release");

            // 8. Reverse load order (B first, then A) works symmetrically and rejects external pre-patched prologues.
            var extBlocked = NativeDetourCoordinator.Acquire(
                impactTarget,
                filterAPtr,
                _ => true,
                _ => (origResolvePtr, null),
                regKey);
            Check(extBlocked.Kind == NativeDetourCoordinator.AcquireKind.Failed,
                "counterexample: refuse attach when uncoordinated external detour already patched target prologue");

            // 9. Projectile impact dispatch passes all 7 Windows x64 parameters cleanly.
            var pTrace = new List<string>();
            FakeProjectileNative origImpact = (s, f, p, r, hp, hn, m) =>
                pTrace.Add($"origImpact({s},{f},{p},{r},{hp},{hn},{m})");
            FakeProjectileFilter pFilterB = (s, f, p, r, hp, hn, m) =>
            {
                pTrace.Add("pFilterB");
                return 0;
            };
            FakeProjectileFilter pFilterA = (s, f, p, r, hp, hn, m) =>
            {
                pTrace.Add($"pFilterA({p}->{r})");
                return (byte)(p == 999UL ? 1 : 0);
            };
            IntPtr origImpactPtr = Marshal.GetFunctionPointerForDelegate(origImpact);
            IntPtr pFilterBPtr = Marshal.GetFunctionPointerForDelegate(pFilterB);
            IntPtr pFilterAPtr = Marshal.GetFunctionPointerForDelegate(pFilterA);

            IntPtr[][] impactBox = null;
            int impactDetaches = 0;
            var impB = Peer.Acquire(
                impactTarget, pFilterBPtr, _ => false,
                box => { impactBox = box; return (origImpactPtr, () => impactDetaches++); },
                regKey);
            var impA = NativeDetourCoordinator.Acquire(
                impactTarget, pFilterAPtr, _ => true,
                _ => (IntPtr.Zero, null),
                regKey);
            Check(impB.Kind == Peer.AcquireKind.InstalledPrimary &&
                  impA.Kind == NativeDetourCoordinator.AcquireKind.JoinedExisting,
                "projectile reverse order (B then A) shares single native hook");

            NativeDetourCoordinator.DispatchProjectileImpact(
                impactBox, impB.Trampoline, new IntPtr(11), new IntPtr(22), 100UL, 200UL, new IntPtr(33), new IntPtr(44), new IntPtr(55));
            Check(string.Join("|", pTrace) == "pFilterB|pFilterA(100->200)|origImpact(11,22,100,200,33,44,55)",
                "projectile pass-through forwards all 7 x64 ABI args to both filters and original trampoline");

            pTrace.Clear();
            NativeDetourCoordinator.DispatchProjectileImpact(
                impactBox, impB.Trampoline, new IntPtr(11), new IntPtr(22), 999UL, 200UL, new IntPtr(33), new IntPtr(44), new IntPtr(55));
            Check(string.Join("|", pTrace) == "pFilterB|pFilterA(999->200)",
                "projectile block short-circuits before original trampoline");

            Check(NativeDetourCoordinator.Release(impactTarget, pFilterAPtr, regKey) == NativeDetourCoordinator.ReleaseKind.RemovedKeptShared &&
                  NativeDetourCoordinator.Release(impactTarget, pFilterBPtr, regKey) == NativeDetourCoordinator.ReleaseKind.RemovedKeptShared &&
                  impactDetaches == 0,
                "projectile release retains empty forwarder after both unload");
            var reload = Peer.Acquire(resolveTarget, filterAPtr, _ => true, _ => throw new Exception("unexpected reinstall"), regKey);
            Check(reload.Kind == Peer.AcquireKind.JoinedExisting && reload.Trampoline == origResolvePtr && Peer.Release(resolveTarget,filterAPtr,regKey)==Peer.ReleaseKind.RemovedKeptShared,"reload reuses empty slot across assemblies");

            GC.KeepAlive(origResolve);
            GC.KeepAlive(filterA);
            GC.KeepAlive(filterB);
            GC.KeepAlive(origImpact);
            GC.KeepAlive(pFilterA);
            GC.KeepAlive(pFilterB);
        }
    }
}
