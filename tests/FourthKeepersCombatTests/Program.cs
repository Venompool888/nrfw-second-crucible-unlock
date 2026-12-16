using Il2Cpp;
using Il2CppMoon.Pooling;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Wwise;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using static CrucibleUnlock.FourthKeepersPolicy;

namespace CrucibleUnlock;

internal static partial class FourthKeepersRuntime
{
    private static int _checks;
    private static readonly EntityRef Gs = new(1), Ss = new(2), Player = new(3);
    private static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception("FAIL " + description);
        _checks++;
    }

    private static unsafe void TestControllerAndLock(Frame f)
    {
        f.Dead = default;
        f.Hero = new(new(default, default, new(65536)), default);
        f.Actions[1] = f.Actions[2] = f.Actions[3] = default;
        f.Pawns[1].ControllerRef = new(6);
        f.Controllers[6] = f.Controllers[1];
        Check(FindKeeperController(f, Gs) == (byte*)(f.Controllers + 6), "read the pawn's separate controller");
        f.Controllers[6].ControlledEntityRef = Ss;
        Check(FindKeeperController(f, Gs) == null, "never edit a borrowed controller");
        f.Pawns[1].ControllerRef = new(7);
        Check(FindKeeperController(f, Gs) == null, "no self fallback on a stale pawn");
        f.Pawns[1].ControllerRef = default;

        ResetGrabState();
        _phaseTwoStart = 0;
        f.TimeSinceStart = new(4 * 65536);
        int count = f.Attempts;
        f.Actions[1].BlockActionExecution = true;
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count, "blocked greatsword never starts");
        f.Actions[1] = default;
        f.Actions[3].ExclusiveLayerMask = 2;
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count, "a player with an exclusive action keeps control");
        f.Actions[3].ExclusiveLayerMask = 1;
        f.MissingAction = Player;
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count, "missing victim action component is not idle");
        f.MissingAction = default;
        f.IsVerified = false;
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count && _lastGrab < 0, "a predicted tick cannot commit a throw cooldown");
        f.IsVerified = true;
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count + 1, "only the action layer blocks the verified grab");
        for (int i = 1; i <= 2; ++i)
        {
            EntityRef actor = i == 1 ? Gs : Ss;
            f.Begin(i == 1 ? GreatSwordGrabGuid : SwordShieldGrabGuid, actor, Player);
            ref var state = ref f.Directors[i - 1].InstanceData;
            f.Actions[3].BlockActionExecution = true;
            UpdateActiveGrabLock(f, actor, shield: i == 2);
            Check(!state.ShouldLockVictim, "no lock when victim playback is blocked");
            f.Actions[3].BlockActionExecution = false;
            f.Actions[3].ActionLayerData.Id.Value = Frame.Dummy;
            UpdateActiveGrabLock(f, actor, shield: i == 2);
            Check(!state.ShouldLockVictim, "never steal a victim from another director");
            f.Actions[3].ActionLayerData.Id.Value = 23089946692099618L;
            UpdateActiveGrabLock(f, actor, shield: i == 2);
            Check(state.ShouldLockVictim, "a regular interruptible action can be caught");
            state.FailedLockVictim = true;
            state.ShouldLockVictim = false;
            UpdateActiveGrabLock(f, actor, shield: i == 2);
            Check(!state.ShouldLockVictim, "a missed grab cannot reacquire");
        }
        f.Actions[3] = default;
        f.Actions[1] = default;
        f.Actions[2] = default;
        Check(ReadyForCoordinator(f, Gs, Ss), "two ready idle actors can blink");
        f.Actions[2].ExclusiveLayerMask = 2;
        Check(!ReadyForCoordinator(f, Gs, Ss), "exclusive action layer prevents the two idle actors from receiving orders");
        f.Actions[2].ActionLayerData.Id.Value = KeepersBlinkGuid;
        Check(ReadyForCoordinator(f, Gs, Ss), "ongoing blink keeps its native follow-up checks");
        f.Actions[2] = default;
        f.TimeSinceStart = new(16 * 65536 - 1092);
        f.Actions[2].ActionLayerData.Id.Value = SwordShieldDashGuid;
        TryGreatSwordGrab(f, Gs, Ss);
        f.Actions[2] = default;
        f.TimeSinceStart = new(16 * 65536);
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count + 1, "dash recovery outlasts the prior throw cooldown");
        f.TimeSinceStart = new(17 * 65536);
        f.Refuse = true;
        TryGreatSwordGrab(f, Gs, Ss);
        f.Refuse = false;
        f.TimeSinceStart = new(19 * 65536);
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count + 2, "a rejected throw waits three seconds");
        f.TimeSinceStart = new(20 * 65536);
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == count + 3, "native refusal does not consume the full cooldown");
    }

    private static unsafe void TestRelayBounds(Frame f)
    {
        f.Dead = default;
        f.Actions[2] = default;
        f.Begin(GreatSwordGrabGuid, Gs, Player);
        ref var state = ref f.Directors[0].InstanceData;
        state.VictimLocked = state.WasVictimLocked = true;
        state.Time = new(144179);
        var floor = new FPVector3(new(ArenaCenterXRaw), new(ArenaCenterYRaw), new(ArenaCenterZRaw));
        f.Keeper = new(floor, new(default, default, new(65536)));
        TrialRepairLog.Entries.Clear();
        f.Actions[2].BlockActionExecution = true;
        Check(!UpdateActiveGrabLock(f, Gs, partner: Ss), "blocked shield never receives a relay destination");
        f.Actions[2] = default;
        f.Dead = Player;
        Check(!UpdateActiveGrabLock(f, Gs, partner: Ss), "a dead victim cannot be passed on");
        f.Dead = default;
        f.Controllers[2].ControlledEntityRef = Gs;
        Check(!UpdateActiveGrabLock(f, Gs, partner: Ss), "a mismatched relay controller never receives an order");
        f.Controllers[2].ControlledEntityRef = Ss;
        int before = f.NavCalls;
        Check(UpdateActiveGrabLock(f, Gs, partner: Ss), "a clear lane permits a catch");
        Check(f.NavCalls > before, "a live catch checks its proposed destination before the native blink");
        f.Keeper = f.Keeper with { Position = floor with { Z = new(ArenaCenterZRaw + 14 * 65536) } };
        Check(!UpdateActiveGrabLock(f, Gs, partner: Ss) && state.VictimLocked, "skip an off-arena catch and let the throw finish");
        for (int i = 0; i < 10; ++i) UpdateActiveGrabLock(f, Gs, partner: Ss);
        Check(TrialRepairLog.Entries.Count(x => x.Contains("SS RELAY wait=landing")) == 1,
            "a blocked landing is diagnosed once per throw");
        Check(TrialRepairLog.Entries.Any(x => x.Contains("SS RELAY wait=victim")) &&
            TrialRepairLog.Entries.Any(x => x.Contains("SS RELAY wait=shield")),
            "tell an unavailable shield apart from a missing player");
        f.Keeper = f.Keeper with { Position = floor };
        var navigate = f.Navigate;
        f.Navigate = _ => null;
        Check(!UpdateActiveGrabLock(f, Gs, partner: Ss), "an unwalkable landing suppresses the relay");
        state.Time = new(154666);
        f.Actions[2].ActionLayerData.Id.Value = KeepersBlinkGuid;
        f.Dead = Player;
        Check(!UpdateActiveGrabLock(f, Gs, partner: Ss), "a death during the relay blink aborts the second native handoff");
        f.Dead = default;
        Check(UpdateActiveGrabLock(f, Gs, partner: Ss), "a living victim can pass the second gate after the initial window");
        state.Attacker = Player;
        Check(!UpdateActiveGrabLock(f, Gs, partner: Ss), "never relay another director's held actor");
        state.Attacker = Gs;
        f.Actions[2] = default;
        Check(UpdateActiveGrabLock(f, Gs, partner: Ss), "resume regular coordinator ticks after the window");
        f.Navigate = navigate;
    }

    private static unsafe void TestPairAssets(Frame f)
    {
        bool Refused()
        {
            try { PrepareKeeperPairs(f); return false; }
            catch (InvalidOperationException) { return true; }
        }
        PrepareKeeperPairs(f);
        int before = f.Lookups;
        Check(!TryReadKeeperPair(f, Ss, 1458640203253751914L, true, out _, out _) &&
            !TryReadKeeperPair(f, Gs, GreatSwordDashGuid, false, out _, out _) && before == f.Lookups,
            "ordinary animation frames need no dummy asset lookup");
        f.SSGrab.Baked.AttackerMissedData.TimeOffset = new(1);
        Check(Refused(), "changed whiff branch cannot inherit the relay timing");
        f.SSGrab = new(true);
        f.GSGrab.Baked.VictimData.TimelineData.Duration = new(1);
        Check(Refused(), "reject a changed release time");
        f.GSGrab = new(false);
        f.PairAction = null;
        Check(Refused(), "a missing paired actor driver is caught before spawning");
        f.PairAction = new();
        PrepareKeeperPairs(f);
        f.Begin(GreatSwordGrabGuid, Gs, Player);
        Check(TryReadKeeperPair(f, Gs, Frame.Dummy, false, out _, out _), "look up the proven active dummy");
        f.Directors[0].InstanceData.Attacker = Ss;
        Check(!TryReadKeeperPair(f, Gs, Frame.Dummy, false, out _, out _), "refuse a borrowed attacker slot");
    }

    private static void TestBlinkTimeline(Frame f)
    {
        bool Rejected()
        {
            try { EnsureBlinkPatched(f); return false; }
            catch (InvalidOperationException) { return true; }
        }
        f.Blink = new();
        var main = f.Blink.TimelineData;
        var extra = new TimelineActionData { Pointer = new(2) };
        f.Blink.States.Add(extra);
        f.Blink.States.Add(main);
        f.Blink.States.Add(new TimelineActionData { Pointer = new(3), Sections = extra.Sections });
        EnsureBlinkPatched(f);
        EnsureBlinkPatched(f);
        Check(ReadBlinkShape(main) == BlinkTimelineShape.Patched && ReadBlinkShape(extra) == BlinkTimelineShape.Patched &&
            ReadBlinkShape(f.Blink.States[2]) == BlinkTimelineShape.Patched &&
            main.TeleportRegions.Count == 1 && extra.Sections.Count == 3, "blink repair tolerates reused states and shared lists");
        Check(main.TeleportRegions[0].StartTime.RawValue == 26214 && main.TeleportRegions[0].EndTime.RawValue == 29491 &&
            main.Sections[2].Start.RawValue == 27525 && main.Sections[2].End.RawValue == 53885,
            "0.40 to 0.45 s warp overlaps the 0.42 s follow-up");
        main.TeleportRegions[0].AiSettings.AngleFromTargetFwd = new(1);
        Check(Rejected() && main.TeleportRegions[0].AiSettings.AngleFromTargetFwd.RawValue == 1,
            "never adopt an existing foreign teleport");
        f.Blink = new();
        main = f.Blink.TimelineData;
        extra = new TimelineActionData { Pointer = new(2) };
        f.Blink.States.Add(extra);
        extra.Sections[1].End = new(1000);
        Check(Rejected() && main.Sections.Count == 2 && main.TeleportRegions == null,
            "check every authored window before touching even the first state");
        extra.Sections[1].End = new(26214);
        f.Blink.MovementAllowedDuringAction = true;
        Check(Rejected() && main.Sections.Count == 2, "unknown root motion configuration is not safe to patch");
        f.Blink.MovementAllowedDuringAction = false;
        extra.Sections.RejectAdd = true;
        Check(Rejected() && main.Sections.Count == 2 && main.TeleportRegions == null && extra.TeleportRegions == null,
            "a partial interop write restores every original list");
        extra.Sections.RejectAdd = false;
        EnsureBlinkPatched(f);
        Check(main.Sections.Count == 3 && extra.Sections.Count == 3, "a clean retry after rollback works");
    }

    private static unsafe void TestBlink(Frame f, AiCoordinatorComponent* c)
    {
        f.Dead = default;
        ResetGrabState();
        c->StaticData = CoordinatorGuid;
        var original = new FPVector3(new(ArenaCenterXRaw), new(ArenaCenterYRaw), new(ArenaCenterZRaw));
        for (int i = 1; i <= 2; i++)
        {
            f.Controllers[i].OverrideDestination = original with { X = new(ArenaCenterXRaw + (i == 1 ? 5 : -5) * 65536) };
            f.Controllers[i].OverrideOrientation = new(default, new(65536));
            ref var action = ref f.Actions[i];
            action = default;
            action.ActionLayerData.Id.Value = 3343704259559081122L;
            action.ActionCtx.RootMotionScale = new(new(65536), new(57344), new(65536));
            action.ActionCtx.StartPosition = original;
            action.CurrentExecutionRequestId.Action = 13;
        }
        AfterUpdateKeepers(f, c, 2);
        Check(f.Controllers[1].OverrideDestination.Y.RawValue == 3644129, "dual blink lands on the physical floor above arena Y");
        Check(f.Controllers[1].OverrideDestination.X.RawValue == ArenaCenterXRaw + 5 * 65536,
            "keep a valid native flank exactly");
        Check(f.Actions[1].ActionCtx.RootMotionScale.X.RawValue == 4096 && f.Actions[2].ActionCtx.RootMotionScale.X.RawValue == -4096,
            "opposing steps under one metre before teleport");
        Check(f.Actions[1].ActionCtx.RootMotionScale.Y.RawValue == 57344, "preserve vertical root motion");
        int reads = f.NavCalls;
        AfterUpdateKeepers(f, c, 2);
        Check(reads > 0 && f.NavCalls == reads, "a continuing blink does not probe again");
        f.Actions[1].ActionLayerData.Id.Value = GreatSwordDashGuid;
        f.Actions[2].ActionLayerData.Id.Value = 0;
        f.Controllers[1].OverrideDestination = original;
        AfterUpdateKeepers(f, c, 2);
        Check(f.Controllers[2].OverrideDestination == default, "clear a cancelled cast's stale override");
        Check(f.Controllers[1].OverrideDestination == original, "never clear a replacement destination");

        var east = original with { X = new(ArenaCenterXRaw + 5 * 65536) };
        var north = new FPVector2(default, new(65536));
        f.Navigate = q => q.Z.RawValue >= ArenaCenterZRaw + 65536 ? q : null;
        Check(TryBlinkLanding(f, east, north, false, out var inset) && inset.Z.RawValue == ArenaCenterZRaw + 65536,
            "step toward the original aim when the flank is blocked");
        f.Navigate = q => q.X.RawValue <= ArenaCenterXRaw + 4 * 65536 ? q : null;
        Check(TryBlinkLanding(f, east, north, false, out var centre) && centre.X.RawValue == ArenaCenterXRaw + 4 * 65536,
            "a cliff on the dash line uses the inward alternative");
        Check(!TryBlinkLanding(f, east, north, true, out _), "do not project a catch sideways");
        f.Navigate = q => q with { X = new(q.X.RawValue + 32768), Y = new(ArenaCenterYRaw + 20000) };
        Check(!TryBlinkLanding(f, east, north, true, out _), "nav cannot shift a catch half a metre sideways");
        Check(TryBlinkLanding(f, east, north, false, out _), "ordinary flanks can still use nav's edge correction");
        f.Navigate = q => q.Z.RawValue < ArenaCenterZRaw + 65536 ? null : q with { Z = new(q.Z.RawValue + 32768) };
        Check(!TryBlinkLanding(f, east, north, true, out _), "reject a net correction beyond one metre");
        f.Navigate = q => q with { Y = new(ArenaCenterYRaw + 8 * 65536) };
        Check(!TryBlinkLanding(f, east, north, false, out _), "reject an upper walkway even if floor exists below");
        f.Navigate = q => q with { X = new(q.X.RawValue + 65536) };
        Check(!TryBlinkLanding(f, east, north, false, out _), "reject offsets above nav tolerance");
        f.Navigate = _ => throw new InvalidOperationException();
        Check(TryBlinkLanding(f, original, north, false, out _), "measured inner floor can tolerate an unavailable nav API");
        Check(!TryBlinkLanding(f, original with { X = new(ArenaCenterXRaw + 16 * 65536) }, north, false, out _),
            "do not use the measured fallback across an unknown edge");
        f.Navigate = _ => null;
        f.Actions[1].ActionLayerData.Id.Value = KeepersBlinkGuid;
        f.Actions[1].CurrentExecutionRequestId.Action = 14;
        f.Controllers[1].OverrideDestination = east;
        AfterUpdateKeepers(f, c, 2);
        Check(f.Controllers[1].OverrideDestination == original, "failed landing holds position instead of a random search");
        f.Controllers[1].OverrideDestination = east;
        f.Actions[1].CurrentExecutionRequestId.Action = 15;
        c->StaticData = CoordinatorGuid ^ 1L;
        AfterUpdateKeepers(f, c, 2);
        Check(f.Controllers[1].OverrideDestination == east, "other coordinators remain untouched");
        c->StaticData = CoordinatorGuid;
        AfterUpdateKeepers(f, c, -1);
        Check(f.Controllers[1].OverrideDestination == east, "a skipped native tick must not alter the actor");
    }

    private static unsafe void TestPresentation(Frame f)
    {
        var owner = new HumanoidEnemyView
        {
            EntityRef = Ss, PrimarySoundHost = new SoundHost { Id = 100 },
            MainWeaponView = new EnemyWeaponView { AudioCompanion = new() { WeaponSoundHost = new() { Id = 101 } } },
            OffHandItemView = new EnemyShieldView { AudioCompanion = new() { WeaponSoundHost = new() { Id = 102 } } }
        };
        owner.MainWeaponView.AudioCompanion.Owner = owner;
        owner.OffHandItemView.AudioCompanion.transform = owner.transform;
        ref var action = ref f.Actions[2];
        action = default;
        action.CurrentExecutionRequestId.Action = 9;
        action.CurrentExecutionRequestId.FixedElementField = 3;
        Check(ActionRequest(f.Actions + 2) == 9, "use the action layer request instead of the base layer");
        action.ActionCtx.Time = new(40000); // total age is ahead of this section
        action.ActionLayerData.Id.Value = 2239564534238500356L;
        f.Number = 60;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.Count == 0, "no blade sound before the thrust");
        action.ActionCtx.StateTimeCursor = new(38800);
        f.Number += 35;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (254429022u, 101UL) }), "sword-shield dash uses the active sword host at contact");
        KeepersBossConfigRepair.Tick(f, owner);
        f.Number++;
        action.ActionCtx.StateTimeCursor = new(38900);
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.Count == 1, "do not replay the same thrust");
        AkSoundEngine.Played.Clear();
        action.ActionLayerData.Id.Value = 3900872647672818715L;
        action.CurrentExecutionRequestId.Action++;
        action.ActionCtx.StateTimeCursor = new(14417);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        action.ActionCtx.StateTimeCursor = new(48500);
        f.Number += 31;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (3027362419u, 101UL), (1382764847u, 102UL) }),
            "combo 2C transitions from fast blade to shield");
        AkSoundEngine.Played.Clear();
        action.ActionLayerData.Id.Value = 1458640203253751914L;
        action.CurrentExecutionRequestId.Action++;
        action.ActionCtx.StateTimeCursor = new(79953);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (1382764847u, 102UL) }),
            "late view skips old sounds and merges the overlapping sword and shield windows");
        KeepersBossConfigRepair.Unbind(owner);
        Check(!FourthKeepersPresentation.HasOwners, "release on unbind");
    }

    private static unsafe void TestPairAudio(Frame f)
    {
        var hero = new CharacterView { EntityRef = Player, PrimarySoundHost = new() { Id = 700 } };
        EntityViewTracker.Local = hero;
        var owner = new HumanoidEnemyView
        {
            EntityRef = Gs, PrimarySoundHost = new() { Id = 710 },
            MainWeaponView = new EnemyWeaponView { AudioCompanion = new() { WeaponSoundHost = new() { Id = 711 } } }
        };
        owner.MainWeaponView.AudioCompanion.Owner = owner;
        f.Begin(GreatSwordGrabGuid, Gs, Player);
        ref var grab = ref f.Directors[0].InstanceData;
        AkSoundEngine.Played.Clear();
        grab.Time = new(59000);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (1294706391u, 711UL) }),
            "lunge uses the paired director while the dummy stays at zero");
        AkSoundEngine.Played.Clear();
        grab.Time = new(72100);
        grab.FailedLockVictim = true;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        grab.Time = new(122500);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (4212704829u, 710UL) }), "miss only plays the recovery whoosh");
        AkSoundEngine.Played.Clear();
        f.Begin(GreatSwordGrabGuid, Gs, Player);
        f.Actions[1].CurrentExecutionRequestId.Action++;
        grab.Time = new(72100);
        grab.VictimLocked = grab.WasVictimLocked = true;

        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        grab.Time = new(78900);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        f.Number--;
        KeepersBossConfigRepair.Tick(f, owner);
        f.Number += 2;
        KeepersBossConfigRepair.Tick(f, owner);
        grab.Time = new(122500);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (333064278u, 710UL), (2397222054u, 700UL), (1665344007u, 700UL) }),
            "two victim hits with a single grip even across a repeated or rewound frame");
        AkSoundEngine.Played.Clear();
        grab.VictimLocked = false;
        grab.Time = new(167000);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(AkSoundEngine.Played.Count == 0, "no throw cue after early release");
        KeepersBossConfigRepair.Despawn(owner);
        Check(!FourthKeepersPresentation.HasOwners, "release on return to pool");
    }

    private static unsafe void TestBlinkEffects(Frame f)
    {
        var pool = PoolingSystem.Active = new();
        var view = new HumanoidEnemyView { EntityRef = Gs, PrimarySoundHost = new() { Id = 310 } };
        var start = new FPVector3(new(ArenaCenterXRaw), new(ArenaCenterYRaw), new(ArenaCenterZRaw));
        var end = start with { X = new(ArenaCenterXRaw - 7 * 65536) };
        AkSoundEngine.Played.Clear();
        ref var action = ref f.Actions[1];
        action = default;
        action.ActionLayerData.Id.Value = KeepersBlinkGuid;
        action.ActionCtx.StartPosition = start;
        f.Keeper = f.Keeper with { Position = start };
        f.Controllers[1].OverrideDestination = end;
        f.Standby = Gs;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        Check(pool.Spawns.Count == 0 && AkSoundEngine.Played.Count == 0, "no emission while waiting");
        f.Standby = default;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        Check(pool.Spawns.Count == 1 && pool.Spawns[0].Guid.m_data1 == 4423891456379618016UL &&
            pool.Spawns[0].Point.x == -3616.5f, "spawn departure at the recorded origin");
        action.ActionCtx.StateTimeCursor = new(26870);
        f.Number += 24;
        KeepersBossConfigRepair.Tick(f, view);
        Check(pool.Spawns.Count == 1, "no arrival before actual displacement");
        f.Keeper = f.Keeper with { Position = end };
        action.ActionLayerData.Id.Value = GreatSwordDashGuid;
        action.ActionCtx.StateTimeCursor = default;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        Check(pool.Spawns.Count == 2 && pool.Spawns[1].Guid.m_data1 == 12426819290581535403UL &&
            pool.Spawns[1].Point.x == -3623.5f, "arrival survives a skipped section-5 frame");
        Check(AkSoundEngine.Played.Count == 0, "spawned portals own their sound");
        KeepersBossConfigRepair.Destroy(view);
        Check(pool.Slots.Count > 0 && pool.Slots.All(x => x.Returned), "release all view-owned requests on destruction");
        var pending = PoolingSystem.Active = new() { Loaded = false };
        f.Keeper = f.Keeper with { Position = start };
        action.ActionLayerData.Id.Value = KeepersBlinkGuid;
        action.CurrentExecutionRequestId.Action++;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        action.ActionCtx.StateTimeCursor = new(26700);
        f.Keeper = f.Keeper with { Position = end };
        f.Number += 24;
        KeepersBossConfigRepair.Tick(f, view);
        action.ActionLayerData.Id.Value = GreatSwordDashGuid;
        action.ActionCtx.StateTimeCursor = default;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        Check(AkSoundEngine.Played.SequenceEqual(new[] { (2907302081u, 310UL), (1182563162u, 310UL) }) &&
            pending.Spawns.Count == 0, "one fallback per unloaded portal, no duplicate on dash");
        AkSoundEngine.Played.Clear();
        var fresh = PoolingSystem.Active = new();
        action.CurrentExecutionRequestId.Action++;
        action.ActionLayerData.Id.Value = KeepersBlinkGuid;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        Check(fresh.Spawns.Count == 1 && pending.Slots.All(s => !s.Returned), "a changed world never consumes or releases foreign slots");
        action.ActionLayerData.Id.Value = 0;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        Check(fresh.Spawns.Count == 1, "ordinary interruption never invents an arrival");
        KeepersBossConfigRepair.Unbind(view);
        Check(fresh.Slots.All(s => s.Returned), "new pool requests returned on unbind");
    }

    private static unsafe void TestRelayEffects(Frame f)
    {
        var pool = PoolingSystem.Active = new();
        var hero = new CharacterView { EntityRef = Player, PrimarySoundHost = new() { Id = 904 } };
        var owner = new HumanoidEnemyView { EntityRef = Ss, PrimarySoundHost = new() { Id = 901 } };
        var pairing = new PairedActionView
        {
            EntityRef = f.Begin(SwordShieldGrabGuid, Ss, Player),
            m_attackerView = owner, m_victimView = hero
        };
        hero.transform.position = new(31, 2, 47);
        pairing.QuantumAsset.AssetGuid.Value = SwordShieldGrabGuid;
        EntityViewTracker.Director = pairing;
        EntityViewTracker.Local = hero;
        foreach (int rotation in new[] { 0, 4, 0, 4 })
        {
            var track = new InstantiationAnimator { RotationHandling = rotation };
            track.InstantiationTransform.Target = hero.transform;
            pairing.VictimTimeline.EntityRecords.Add(new TimelineRecord { TimelineItem = track });
        }
        var first = (InstantiationAnimator)pairing.VictimTimeline.EntityRecords[0].TimelineItem;
        AkSoundEngine.Played.Clear();
        ref var state = ref f.Directors[1].InstanceData;
        state.Time = new(45000);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(pool.Spawns.Count == 0, "no impact during shield windup");
        state.Time = new(63700);
        state.VictimLocked = state.WasVictimLocked = pairing.m_victimTimelineStarted = true;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(pool.Spawns.Count == 2 && pool.Spawns[0].Guid.m_data1 == 2027858982716598092UL &&
            pool.Spawns[1].Guid.m_data1 == 7855586910685920841UL &&
            pool.Spawns.All(x => x.Point == hero.transform.position), "the first pair of empty slots follows the actual victim");
        state.Time = new(107300);
        f.Number++;
        AkSoundEngine.Unavailable = true;
        KeepersBossConfigRepair.Tick(f, owner);
        AkSoundEngine.Unavailable = false;
        Check(pool.Spawns.Count == 4 && first.PooledPrefab.Guid.m_data1 == 0, "two marks, no shared track mutation");
        first.PooledPrefab.Guid.m_data1 = 9;
        f.Actions[2].CurrentExecutionRequestId.Action++;
        state.Time = new(63700);
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(pool.Spawns.Count == 4, "skip an authored or third-party effect");
        first.PooledPrefab.Guid.m_data1 = 0;
        f.Actions[2].CurrentExecutionRequestId.Action++;
        pairing.m_victimView = owner;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, owner);
        Check(pool.Spawns.Count == 4, "never attach effects to a recycled director");
        KeepersBossConfigRepair.Unbind(owner);
        Check(pool.Slots.All(s => s.Returned), "release both kinds of impact effect");
    }

    private static unsafe void TestStandbyLoading(Frame f)
    {
        EnemyRestorationReactionViews.Requests = 0;
        var view = new HumanoidEnemyView { EntityRef = Ss, MainWeaponView = new() };
        f.Actions[2] = default;
        f.Number++;
        KeepersBossConfigRepair.Tick(f, view);
        Check(EnemyRestorationReactionViews.Requests == 0, "the front-line shield does not load a flanking animation");
        f.Standby = Ss;
        for (int i = 0; i < 55; ++i)
        {
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
        }
        Check(EnemyRestorationReactionViews.Requests == 1, "the rear shield requests its clip once before wake-up");
        f.Number += 120;
        KeepersBossConfigRepair.Tick(f, view);
        f.Number += 120;
        KeepersBossConfigRepair.Tick(f, view);
        Check(EnemyRestorationReactionViews.Requests == 2, "retry a pending source and stop once available");
        KeepersBossConfigRepair.Unbind(view);
        f.Standby = default;
    }

    private static unsafe void TestDashTrail(Frame f)
    {
        foreach (bool greatSword in new[] { true, false })
        {
            var actor = greatSword ? Gs : Ss;
            var view = new HumanoidEnemyView { EntityRef = actor };
            var trail = new UnityEngine.GameObject();
            view.transform.Trail = trail.transform;
            ref var action = ref f.Actions[actor.Raw];
            action = default;
            action.ActionLayerData.Id.Value = greatSword ? GreatSwordDashGuid : SwordShieldDashGuid;
            long begin = greatSword ? 39321 : 32768;
            long end = greatSword ? 65536 : 58982;
            action.ActionCtx.StateTimeCursor = new(begin - 1);
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            Check(!trail.activeSelf, "no afterimage during dash anticipation");
            action.ActionCtx.StateTimeCursor = new(begin);
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            Check(trail.activeSelf && trail.Changes == 1, "dash acceleration enables the existing body trail");
            action.ActionCtx.StateTimeCursor = new(end - 1);
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            Check(trail.activeSelf && trail.Changes == 1, "do not restart the trail every frame");
            action.ActionCtx.StateTimeCursor = new(end);
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            Check(!trail.activeSelf && trail.Changes == 2, "end the trail on recovery");
            action.CurrentExecutionRequestId.Action++;
            action.ActionCtx.StateTimeCursor = new(begin + 1000);
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            action.ActionLayerData.Id.Value = KeepersBlinkGuid;
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            Check(!trail.activeSelf && trail.Changes == 4, "never draw across the next teleport");
            action.ActionLayerData.Id.Value = greatSword ? GreatSwordDashGuid : SwordShieldDashGuid;
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            KeepersBossConfigRepair.Despawn(view);
            Check(!trail.activeSelf && trail.Changes == 6, "pool return restores an interrupted effect");
            trail.activeSelf = true;
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            KeepersBossConfigRepair.Unbind(view);
            Check(trail.activeSelf && trail.Changes == 6, "respect a trail enabled by another variation");
            trail.activeSelf = false;
            f.Number++;
            f.Standby = actor;
            KeepersBossConfigRepair.Tick(f, view);
            Check(!trail.activeSelf, "a standby keeper must not trail");
            f.Standby = default;
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            Check(trail.activeSelf, "the live actor can trail");
            f.Standby = actor;
            f.Number++;
            KeepersBossConfigRepair.Tick(f, view);
            Check(!trail.activeSelf, "standby interrupts the trail");
            f.Standby = default;
            KeepersBossConfigRepair.Unbind(view);
        }
    }

    private static unsafe void TestImpactBinding(Frame f)
    {
        var view = new HumanoidEnemyView { EntityRef = Ss, MainWeaponView = new() };
        var blade = view.MainWeaponView;
        var audio = blade.AudioCompanion;
        var empty = audio.WeaponTypeSwitch;
        audio.WeaponSoundHost = new SoundHost { Id = 100 };
        audio.Owner = view;
        f.Actions[2] = default;
        AkSoundEngine.Played.Clear();
        void Tick() { f.Number++; KeepersBossConfigRepair.Tick(f, view); }
        Tick();
        Check(audio.WeaponTypeSwitch == empty, "ignore an unrelated main hand");
        blade.WeaponData.Id.Value = 717510086814971040L;
        audio.Owner = new HumanoidEnemyView();
        Tick();
        Check(audio.WeaponTypeSwitch == empty, "never repair a borrowed host");
        audio.Owner = null;
        Tick();
        Check(audio.WeaponTypeSwitch == empty, "wait for owner or child binding before writing");
        audio.Owner = view;
        Tick();
        var repair = audio.WeaponTypeSwitch;
        Check(repair != empty && repair.SerializedGuid == new Il2CppMoon.SerializableGuid("7B5CEF8C-E5C7-422B-8BF1-843C63FD0B9F") &&
            repair.m_mediaGroupGuid == new Il2CppMoon.SerializableGuid("8E6175ED-D322-4BC7-8D4E-C8B70792DC55"),
            "fill the missing native enemy straight sword impact selector");
        Tick();
        Check(audio.WeaponTypeSwitch == repair && AkSoundEngine.Played.Count == 0, "never fake a contact or rebuild every frame");
        view.MainWeaponView = null;
        Tick();
        Check(audio.WeaponTypeSwitch == empty, "unequip restores the exact original selector");
        view.MainWeaponView = blade;
        audio.Owner = null;
        audio.transform = view.transform;
        Tick();
        Check(audio.WeaponTypeSwitch != empty, "allow a private child weapon while the owner link is absent");
        var other = audio.WeaponTypeSwitch = new() { SerializedGuid = new(7, 1) };
        KeepersBossConfigRepair.Unbind(view);
        Check(audio.WeaponTypeSwitch == other, "respect a subsequent writer on unbind");
        Tick();
        Check(audio.WeaponTypeSwitch == other, "preserve a nonempty native override");
        KeepersBossConfigRepair.Despawn(view);
        audio.WeaponTypeSwitch = empty;
        KeepersBossConfigRepair.InCouncil = false;
        Tick();
        Check(audio.WeaponTypeSwitch == empty, "other restored encounters stay untouched");
        KeepersBossConfigRepair.InCouncil = true;
        Tick();
        Check(audio.WeaponTypeSwitch != empty, "entering this encounter enables its private binding");
        KeepersBossConfigRepair.Destroy(view);
        Check(audio.WeaponTypeSwitch == empty, "destroy restores a still owned selector");
    }

    private static unsafe void Main()
    {
        AiControllerComponent* ai = stackalloc AiControllerComponent[7];
        PawnComponent* pawns = stackalloc PawnComponent[4];
        ActionComponent* actions = stackalloc ActionComponent[4];
        PairedActionComponent* directors = stackalloc PairedActionComponent[2];
        var f = new Frame { Pawns = pawns, Controllers = ai, Actions = actions, Directors = directors };
        for (int i = 0; i < 4; i++) { ai[i] = default; actions[i] = default; pawns[i] = default; }
        ai[1].ControlledEntityRef = Gs;
        ai[2].ControlledEntityRef = Ss;
        ai[1].AttackTargetRef = ai[2].AttackTargetRef = Player;
        ResetGrabState();
        PrepareKeeperPairs(f);
        AiCoordinatorComponent coordinator = new() { Phase = 2, Second = Ss, Third = Gs, Owner = new(4) };
        coordinator.RuntimeData._Keepers.CoordinatedDashTimestamp = new(7 * 65536);
        HandlePhaseTwoWake(f, &coordinator);
        Check(coordinator.RuntimeData._Keepers.CoordinatedDashTimestamp.RawValue < 1092,
            "a short fight can open with the first native double dash");
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == 0, "wake frame remains free for native double dash");
        f.TimeSinceStart = new(2 * 65536);
        TryGreatSwordGrab(f, Gs, Ss);
        Check(f.Attempts == 1 && directors[0].Data.Id.Value == 1484833376915808628L, "greatsword uses paired action");
        ref var attack = ref directors[0].InstanceData;
        f.Invincible = Player;
        UpdateActiveGrabLock(f, Gs);
        Check(!attack.ShouldLockVictim, "dodge in the windup avoids the first grab");
        f.Invincible = default;
        UpdateActiveGrabLock(f, Gs);
        Check(attack.ShouldLockVictim, "valid first contact");
        attack.VictimLocked = attack.WasVictimLocked = true;
        attack.Time = new(111412);
        f.TimeSinceStart = new(242484);
        UpdateActiveGrabLock(f, Gs, partner: Ss);
        Check(ai[2].CombatActionAllowedTimestamp.RawValue > 242484, "leave the idle shield available while the throw is confirmed");
        Check(ai[2].CombatActionAllowedTimestamp.RawValue <= 249038, "a lost throw cannot leave a long AI pause");
        ai[2].CombatActionAllowedTimestamp = new(500000);
        UpdateActiveGrabLock(f, Gs, partner: Ss);
        Check(ai[2].CombatActionAllowedTimestamp.RawValue == 500000, "respect a longer native cooldown");
        ai[2].CombatActionAllowedTimestamp = default;
        actions[2].ActionLayerData.Id.Value = 23089946692099618L;
        UpdateActiveGrabLock(f, Gs, partner: Ss);
        Check(ai[2].CombatActionAllowedTimestamp.RawValue == 0, "a busy shield keeps its current attack");
        actions[2] = default;
        f.Frozen = Ss;
        UpdateActiveGrabLock(f, Gs, partner: Ss);
        Check(ai[2].CombatActionAllowedTimestamp.RawValue == 0, "no reservation while frozen");
        f.Frozen = default;
        attack.Time = new(154666);
        UpdateActiveGrabLock(f, Gs, partner: Ss);
        Check(ai[2].CombatActionAllowedTimestamp.RawValue == 0, "no reservation after the last handoff tick");
        f.Begin(2830999542154224409L, Ss, Player);
        ref var relay = ref directors[1].InstanceData;
        f.Invincible = Player;
        UpdateActiveGrabLock(f, Ss, shield: true);
        Check(!relay.ShouldLockVictim, "a dodge after release can escape the handoff");
        Check(attack.ShouldLockVictim, "observing the relay never writes the first director");
        f.Invincible = default;
        UpdateActiveGrabLock(f, Ss, shield: true);
        Check(relay.ShouldLockVictim, "the sword can catch the released player");
        f.Hero = new(new(default, default, new(12 * 65536)), default);
        UpdateActiveGrabLock(f, Ss, shield: true);
        Check(!relay.ShouldLockVictim, "a distant victim cannot be pulled back by the relay");
        _soloKeeperRaw = 2;
        f.Survivor = Ss;
        f.Dead = Gs;
        relay.ShouldLockVictim = true;
        Check(TickSoloKeeper(f) && !relay.ShouldLockVictim, "shield finishes its dodge check if the partner falls during windup");
        f.TimeSinceStart = new(30 * 65536);
        actions[2] = default;
        TickSoloKeeper(f);
        Check(f.Attempts == 1, "a lone shield cannot start another paired combo");
        f.Survivor = Gs;
        Check(!TickSoloKeeper(f), "replaced survivor invalidates old ownership");

        TestControllerAndLock(f);
        TestRelayBounds(f);
        TestBlink(f, &coordinator);
        TestBlinkTimeline(f);
        TestPairAssets(f);
        TestPresentation(f);
        TestPairAudio(f);
        TestBlinkEffects(f);
        TestRelayEffects(f);
        TestDashTrail(f);
        TestImpactBinding(f);
        TestCueWindows();
        TestCueOwnership(f);
        TestRepeatEffects(f);
        TestHandoff(f);
        TestStandbyLoading(f);
        TestCoordinator(f);
        Console.WriteLine($"PASS {_checks} linked Keepers combat checks");
    }
}
