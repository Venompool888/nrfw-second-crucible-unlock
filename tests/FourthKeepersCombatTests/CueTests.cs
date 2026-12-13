using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using Il2CppPhoton.Deterministic;
using Il2CppMoon.Pooling;
using static CrucibleUnlock.FourthKeepersPolicy;

namespace CrucibleUnlock;

internal static partial class FourthKeepersRuntime
{
    private static void TestCueWindows()
    {
        // Baked 60 Hz collider markers, with the close combo3B windows
        // merged per sweep and a single shield contact at frame 72.
        var list = new Dictionary<long, (int At, uint Sword, uint Shield)[]>
        {
            [2441463125844474514] = new[] { (40,230534328u,0u), (98,3027362419u,0u), (129,825628938u,0u) },
            [3291275964824042458] = new[] { (40,230534328u,0u), (61,3027362419u,0u) },
            [391605544557154539] = new[] { (8,3027362419u,0u), (42,617021321u,0u) },
            [3900872647672818715] = new[] { (13,3027362419u,0u), (44,0u,1382764847u) },
            [1414627102908408391] = new[] { (49,230534328u,0u), (79,3027362419u,0u) },
            [1006999470585986710] = new[] { (22,3027362419u,0u), (45,0u,1382764847u) },
            [162137137991913126] = new[] { (41,0u,1382764847u), (47,617021321u,0u), (76,825628938u,0u) },
            [3495157669146512124] = new[] { (23,0u,2499435508u) },
            [1458640203253751914] = new[] { (29,3027362419u,0u), (47,617021321u,0u), (72,0u,1382764847u) },
            [23089946692099618] = new[] { (39,0u,1382764844u), (99,0u,1382764847u) },
            [2239564534238500356] = new[] { (35,254429022u,0u) }
        };
        foreach (var fps in new[] { 20, 30, 60, 120 })
        {
            int number = 0;
            var state = new FourthKeeperCues();
            foreach (var (action, markers) in list)
            {
                int next = 0;
                for (int tick = 0; tick < 3 * fps; ++tick)
                {
                    var sample = new KeeperSample { Action = action, Request = 20, Frame = number++, Time = tick * 65536L / fps };
                    if (!state.Advance(sample, false, out var audio)) throw new Exception("dropped a fresh sample");
                    if (audio.Blade == 0 && audio.Shield == 0) continue;
                    if (next >= markers.Length) throw new Exception("duplicate swing");
                    var expected = markers[next++];
                    if (tick != (expected.At * fps + 59) / 60 || audio.Blade != expected.Sword || audio.Shield != expected.Shield)
                        throw new Exception($"marker mismatch on {action} at {fps} Hz");
                }
                Check(next == markers.Length, $"all swings on {action} at {fps} Hz");
            }
        }
        foreach (long action in new[] { GreatSwordDashGuid, 1496781608746759672L, 2122162585542657617L })
        {
            var state = new FourthKeeperCues();
            bool quiet = true;
            for (int tick = 0; tick <= 180; tick++)
            {
                state.Advance(new KeeperSample { Action = action, Frame = tick, Time = tick * 65536 / 60 },
                    action == GreatSwordDashGuid, out var cue);
                quiet &= cue.Blade == 0 && cue.Shield == 0 && cue.Body == 0;
            }
            Check(quiet, "leave authored greatsword, block and parry sounds alone");
        }
        foreach (bool greatSword in new[] { true, false })
        foreach (bool miss in new[] { true, false })
        {
            var state = new FourthKeeperCues();
            int grip = 0, fail = 0, hit = 0, draw = 0;
            for (int tick = 0; tick <= 300; ++tick)
            {
                int contact = greatSword ? 66 : 52;
                var sample = new KeeperSample
                {
                    Action = greatSword ? GreatSwordGrabGuid : SwordShieldGrabGuid,
                    Frame = tick, Time = tick * 65536 / 60, Director = 19, Victim = Player.Raw,
                    Held = !miss && tick >= contact && tick < contact + 128,
                    Missed = miss && tick >= contact
                };
                state.Advance(sample, greatSword, out var cue);
                if (cue.Body == 333064278u) grip++;
                if (cue.Body == 4212704829u) fail++;
                if (cue.Body == 1199887511u) draw++;
                if (cue.Victim != 0) hit++;
            }
            Check(draw == 1 && (miss ? grip == 0 && fail == 1 && hit == 0 : grip == 1 && fail == 0 && hit == 2),
                "misses and paired successes have disjoint sounds");
        }
    }

    private static unsafe void TestRepeatEffects(Frame f)
    {
        var pool = PoolingSystem.Active = new();
        var owner = new HumanoidEnemyView { EntityRef = Gs, PrimarySoundHost = new() { Id = 123 } };
        var start = new FPVector3(new(ArenaCenterXRaw), new(ArenaCenterYRaw), new(ArenaCenterZRaw));
        var goal = start with { Z = new(ArenaCenterZRaw + 5 * 65536) };
        ref var action = ref f.Actions[1];
        action = default;
        for (int i = 1; i <= 5; i++)
        {
            action.CurrentExecutionRequestId.Action = i;
            action.ActionLayerData.Id.Value = KeepersBlinkGuid;
            action.ActionCtx.StateTimeCursor = default;
            action.ActionCtx.StartPosition = start;
            f.Keeper = f.Keeper with { Position = start };
            f.Controllers[1].OverrideDestination = goal;
            f.Number += 300;
            KeepersBossConfigRepair.Tick(f, owner);
            action.ActionCtx.StateTimeCursor = new(26600);
            f.Keeper = f.Keeper with { Position = goal };
            f.Number += 24;
            KeepersBossConfigRepair.Tick(f, owner);
            Check(pool.Spawns.Count == i * 2, "both portals can spawn on blink " + i);
        }
        Check(AkSoundEngine.Played.Count == 0, "repeated native portals own their own sound");
        KeepersBossConfigRepair.Despawn(owner);
        Check(pool.Slots.All(s => s.Returned), "release depleted and current reservations");

        owner.EntityRef = Ss;
        pool.FailLookup = true;
        f.Begin(SwordShieldGrabGuid, Ss, Player);
        f.Directors[1].InstanceData.Time = new(6000);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (1199887511u, 123UL) }), "unavailable FX do not mute the grab windup");
        KeepersBossConfigRepair.Unbind(owner);
        AkSoundEngine.Played.Clear();
    }

    private static unsafe void TestCueOwnership(Frame f)
    {
        var view = new HumanoidEnemyView
        {
            EntityRef = Ss, MainWeaponView = new(), PrimarySoundHost = new() { GameObject = 121 }
        };
        view.MainWeaponView.AudioCompanion.Owner = view;
        var host = view.MainWeaponView.AudioCompanion.WeaponSoundHost = new() { Id = 31, IsActive = false };
        AkSoundEngine.Played.Clear();
        ref var action = ref f.Actions[2];
        action = default;
        action.ActionLayerData.Id.Value = SwordShieldDashGuid;
        action.ActionCtx.StateTimeCursor = new(39000);
        void Tick() { f.Number++; KeepersBossConfigRepair.Tick(f, view); }
        Tick();
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (254429022u, 121UL) }), "inactive sword host falls back to the same character");
        host.IsActive = true;
        f.MissingAction = Ss;
        Tick();
        f.MissingAction = default;
        Tick();
        Check(AkSoundEngine.Played.Count == 1, "missing one action frame never re-arms a played marker");
        action.CurrentExecutionRequestId.Action++;
        Tick();
        Check(AkSoundEngine.Played.Last() == (254429022u, 31UL), "a fresh execution can replay the marker");
        host.Id = 0;
        view.PrimarySoundHost.IsActive = false;
        action.CurrentExecutionRequestId.Action++;
        Tick();
        Check(AkSoundEngine.Played.Count == 2, "no global sound when both local hosts are unavailable");
        f.Context = new();
        host.Id = 43;
        Tick();
        Check(AkSoundEngine.Played.Last() == (254429022u, 43UL), "a fresh world owns its own marker state");
        view.PrimarySoundHost.IsActive = true;
        view.MainWeaponView.AudioCompanion.Owner = new HumanoidEnemyView();
        action.CurrentExecutionRequestId.Action++;
        Tick();
        Check(AkSoundEngine.Played.Count == 4 && AkSoundEngine.Played.Last() == (254429022u, 121UL), "a re-equipped weapon cannot emit on the wrong actor");
        view.MainWeaponView.AudioCompanion.Owner = null;
        action.CurrentExecutionRequestId.Action++;
        Tick();
        Check(AkSoundEngine.Played.Count == 5 && AkSoundEngine.Played.Last() == (254429022u, 121UL), "an unowned detached emitter cannot play at a stale position");
        view.MainWeaponView.AudioCompanion.Owner = view;
        TrialRepairLog.Entries.Clear();
        AkSoundEngine.Reject = true;
        for (int i = 0; i < 4; i++)
        {
            action.CurrentExecutionRequestId.Action++;
            Tick();
        }
        AkSoundEngine.Reject = false;
        Check(TrialRepairLog.Entries.Count(e => e.Contains("event=254429022") && e.Contains("rejected")) == 1,
            "report repeated audio rejections once per binding and event");
        int issued = AkSoundEngine.Played.Count;
        int previousFrame = f.Number;
        f.Number = 0;
        BeginViewSession();
        Tick();
        Check(AkSoundEngine.Played.Count == issued + 1, "a new game can reuse the same actor, view and context identifiers");
        f.Number = previousFrame + 1;
        f.Dead = Ss;
        Tick();
        Check(!FourthKeepersPresentation.HasOwners, "dead actors release playback");
        f.Dead = default;
        AkSoundEngine.Played.Clear();
    }
}
