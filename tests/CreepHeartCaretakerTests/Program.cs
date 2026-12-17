using System;
using System.Collections.Generic;
using SandboxTools;

namespace CreepHeartCaretakerTests;

internal sealed class FakeCaretakerAssetReader : ICaretakerAssetReader
{
    public HashSet<long> StrippedGuids { get; } = new HashSet<long>();
    public Dictionary<long, CaretakerNpcSnapshot> Npcs { get; } = new Dictionary<long, CaretakerNpcSnapshot>();
    public Dictionary<long, CaretakerEntitySnapshot> Entities { get; } = new Dictionary<long, CaretakerEntitySnapshot>();
    public Dictionary<long, CaretakerControllerSnapshot> Controllers { get; } = new Dictionary<long, CaretakerControllerSnapshot>();
    public Dictionary<long, CaretakerViewSnapshot> Views { get; } = new Dictionary<long, CaretakerViewSnapshot>();
    public Dictionary<long, CaretakerActionSnapshot> Actions { get; } = new Dictionary<long, CaretakerActionSnapshot>();
    public HashSet<long> Projectiles { get; } = new HashSet<long>();
    public Dictionary<long, CaretakerDamageResolverSnapshot> DamageResolvers { get; } = new Dictionary<long, CaretakerDamageResolverSnapshot>();

    public bool IsGuidStripped(long guid) => StrippedGuids.Contains(guid);
    public CaretakerNpcSnapshot ReadNpc(long npcGuid) => Npcs.TryGetValue(npcGuid, out var v) ? v : null;
    public CaretakerEntitySnapshot ReadEntity(long entityGuid) => Entities.TryGetValue(entityGuid, out var v) ? v : null;
    public CaretakerControllerSnapshot ReadController(long controllerGuid) => Controllers.TryGetValue(controllerGuid, out var v) ? v : null;
    public CaretakerViewSnapshot ReadView(long viewGuid) => Views.TryGetValue(viewGuid, out var v) ? v : null;
    public CaretakerActionSnapshot ReadAction(long actionGuid) => Actions.TryGetValue(actionGuid, out var v) ? v : null;
    public bool ProjectileExists(long projectileGuid) => Projectiles.Contains(projectileGuid);
    public CaretakerDamageResolverSnapshot ReadDamageResolver(long damageResolverGuid) => DamageResolvers.TryGetValue(damageResolverGuid, out var v) ? v : null;
}

internal static class Program
{
    private const long CaretakerViewGuid = 710000001L;
    private const long CascadeActionGuid = 720000001L;
    private const long SetupActionGuid = 720000002L;
    private const long SkeetoEntityGuid = 730000001L;
    private const long SkeetoViewGuid = 730000002L;
    private const long TentacleViewGuid = 740000001L;
    private const long CaretakerTeamGuid = 750000001L;
    private const long ResolverGuid = 760000001L;
    private const long HitReactionGuid = 760000002L;
    private const long DeathReactionGuid = 760000003L;

    private static int _checks;
    private static int _failures;

    private static void Check(bool condition, string name)
    {
        _checks++;
        if (condition)
        {
            Console.WriteLine($"  PASS: {name}");
        }
        else
        {
            _failures++;
            Console.WriteLine($"  FAIL: {name}");
        }
    }

    private static FakeCaretakerAssetReader CreateValidCaretakerReader(bool rootInstantiated = true)
    {
        var r = new FakeCaretakerAssetReader();
        r.Npcs[CreepHeartCaretakerPolicy.CaretakerNpcGuid] = new CaretakerNpcSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerNpcGuid,
            Name = CreepHeartCaretakerPolicy.NpcAssetName,
            IsHumanoid = false,
            EntityGuid = CreepHeartCaretakerPolicy.CaretakerEntityGuid,
            ControllerGuid = CreepHeartCaretakerPolicy.CaretakerControllerGuid,
            TeamGuid = CaretakerTeamGuid,
            InteractionGuid = 0L,
        };
        r.Npcs[CreepHeartCaretakerPolicy.RabbitSkeetoNpcGuid] = new CaretakerNpcSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.RabbitSkeetoNpcGuid,
            Name = "npcRabbitSkeeto",
            IsHumanoid = false,
            EntityGuid = SkeetoEntityGuid,
            TeamGuid = CaretakerTeamGuid,
        };

        r.Entities[CreepHeartCaretakerPolicy.CaretakerEntityGuid] = new CaretakerEntitySnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerEntityGuid,
            Name = "creepHeartCaretakerEntityData",
            IsHumanoid = false,
            ViewDataGuid = CaretakerViewGuid,
            DamageResolverGuid = ResolverGuid,
            HasCollisionShape = false,
            DamageReceiverCount = 1,
        };
        r.Entities[SkeetoEntityGuid] = new CaretakerEntitySnapshot
        {
            Guid = SkeetoEntityGuid,
            Name = "rabbitSkeetoEntityData",
            IsHumanoid = false,
            ViewDataGuid = SkeetoViewGuid,
            HasCollisionShape = true,
            DamageReceiverCount = 1,
        };
        r.Entities[CreepHeartCaretakerPolicy.TentaclePopupEntityGuid] = new CaretakerEntitySnapshot
        {
            Guid = CreepHeartCaretakerPolicy.TentaclePopupEntityGuid,
            Name = "tentaclePopupEntityData",
            IsHumanoid = false,
            ViewDataGuid = TentacleViewGuid,
            HasCollisionShape = true,
            DamageReceiverCount = 0,
        };

        r.Views[CaretakerViewGuid] = new CaretakerViewSnapshot
        {
            ViewGuid = CaretakerViewGuid,
            ViewName = CreepHeartCaretakerPolicy.ExpectedViewPrefabName,
            ExistsInSimulation = true,
            WrapperLoaded = true,
            PrefabResolved = true,
            IsRootInstantiated = rootInstantiated,
            PrefabName = CreepHeartCaretakerPolicy.ExpectedViewPrefabName,
            AvatarName = rootInstantiated ? CreepHeartCaretakerPolicy.ExpectedAvatarName : "",
        };
        r.Views[SkeetoViewGuid] = new CaretakerViewSnapshot
        {
            ViewGuid = SkeetoViewGuid,
            ViewName = "rabbitSkeetoView",
            ExistsInSimulation = true,
            WrapperLoaded = true,
            PrefabResolved = true,
            PrefabName = "rabbitSkeetoView",
            AvatarName = "rabbitSkeetoAvatar",
        };
        r.Views[TentacleViewGuid] = new CaretakerViewSnapshot
        {
            ViewGuid = TentacleViewGuid,
            ViewName = "tentaclePopupView",
            ExistsInSimulation = true,
            WrapperLoaded = true,
            PrefabResolved = true,
            PrefabName = "tentaclePopupView",
        };

        r.Controllers[CreepHeartCaretakerPolicy.CaretakerControllerGuid] = new CaretakerControllerSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerControllerGuid,
            Name = "creepHeartCaretakerController",
            IsHumanoid = false,
            MainWeaponGuid = 0L,
            OffhandWeaponGuid = 0L,
            ActionGuids = new[]
            {
                CascadeActionGuid,
                SetupActionGuid,
                CreepHeartCaretakerPolicy.CaretakerSuicideActionGuid,
                CreepHeartCaretakerPolicy.CaretakerBlowActionGuid,
            },
        };

        r.Actions[CascadeActionGuid] = new CaretakerActionSnapshot { Guid = CascadeActionGuid, Name = "cascade" };
        r.Actions[SetupActionGuid] = new CaretakerActionSnapshot { Guid = SetupActionGuid, Name = "setup" };
        r.Actions[CreepHeartCaretakerPolicy.CaretakerSuicideActionGuid] = new CaretakerActionSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerSuicideActionGuid,
            Name = "suicide",
            SpawnMinions = new[]
            {
                new CaretakerMinionSpawnRef(CreepHeartCaretakerPolicy.RabbitSkeetoNpcGuid, 0L),
            },
        };
        r.Actions[CreepHeartCaretakerPolicy.CaretakerBlowActionGuid] = new CaretakerActionSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerBlowActionGuid,
            Name = "blow",
            SpawnEntityGuids = new[] { CreepHeartCaretakerPolicy.TentaclePopupEntityGuid },
        };
        r.Actions[HitReactionGuid] = new CaretakerActionSnapshot { Guid = HitReactionGuid, Name = "hitReact" };
        r.Actions[DeathReactionGuid] = new CaretakerActionSnapshot { Guid = DeathReactionGuid, Name = "deathReact" };
        r.DamageResolvers[ResolverGuid] = new CaretakerDamageResolverSnapshot
        {
            Guid = ResolverGuid,
            DefaultHitReactionGuid = HitReactionGuid,
            DeathHitReactionGuid = DeathReactionGuid,
        };

        return r;
    }

    private static CaretakerSessionContext MakeCtx(
        bool ready = true,
        bool offline = true,
        bool verified = true,
        int players = 1,
        long gen = 10,
        long gamePtr = 1001,
        long storagePtr = 2002) =>
        new CaretakerSessionContext(ready, offline, verified, players, gen, new IntPtr(gamePtr), new IntPtr(storagePtr));

    private static int Main()
    {
        Console.WriteLine("=== CreepHeartCaretaker Policy Positive & Negative Tests (T-179) ===");

        // 1. Positive: full-chain Generic preflight + structured log + AppDomain contract
        var valid = CreateValidCaretakerReader(rootInstantiated: true);
        var passRes = CreepHeartCaretakerPolicy.Verify(valid);
        Check(passRes.Passed && passRes.FailedStage == CaretakerPreflightStage.None,
            "positive: valid Generic Caretaker chain passes preflight");
        Check(passRes.CheckedActions >= 4 && passRes.CheckedSpawns >= 2,
            $"positive: verifies 4 AI actions + RabbitSkeeto & tentaclePopup spawns (actions={passRes.CheckedActions}, spawns={passRes.CheckedSpawns})");
        Check(CreepHeartCaretakerPolicy.CaretakerStateAppDomainKey == "NRFW.SandboxTools.CaretakerState",
            "positive: BCL AppDomain snapshot key matches NRFW.SandboxTools.CaretakerState");

        string logLine = CreepHeartCaretakerPolicy.FormatStructuredLog("preflight", passRes);
        Check(logLine.StartsWith("[caretaker] ", StringComparison.Ordinal) &&
              logLine.Contains("key=creep_heart_caretaker", StringComparison.Ordinal) &&
              logLine.Contains("npc=npcCreepHeartCareTaker:582667508322402530", StringComparison.Ordinal) &&
              logLine.Contains("view=710000001:creepHeartCaretakerViewVariant", StringComparison.Ordinal) &&
              logLine.Contains("avatar=creepHeartAvatar", StringComparison.Ordinal) &&
              logLine.Contains("costume=generic-no-wearables", StringComparison.Ordinal) &&
              logLine.Contains("result=pass", StringComparison.Ordinal) &&
              logLine.Contains("reason=ok", StringComparison.Ordinal),
            "positive: structured log contains key/npc/view/avatar/costume/result/reason");

        // Positive: cold-pool deferred root (PrefabResolved=true, RootInstance=null)
        var cold = CreateValidCaretakerReader(rootInstantiated: false);
        var coldRes = CreepHeartCaretakerPolicy.Verify(cold);
        Check(coldRes.Passed && coldRes.AvatarDisplay == "deferred:creepHeartAvatar",
            "positive: cold pool PrefabResolved=true defers avatar inspection cleanly");

        // 2. Negative: isolation against ordinary purification npcCreepHeart / creepHeartView / InteractionData
        var isoNpc = CreateValidCaretakerReader();
        isoNpc.Npcs[CreepHeartCaretakerPolicy.CaretakerNpcGuid] = new CaretakerNpcSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerNpcGuid,
            EntityGuid = CreepHeartCaretakerPolicy.PurificationCreepHeartEntityGuid,
            ControllerGuid = CreepHeartCaretakerPolicy.CaretakerControllerGuid,
            TeamGuid = CaretakerTeamGuid,
        };
        var isoNpcRes = CreepHeartCaretakerPolicy.Verify(isoNpc);
        Check(!isoNpcRes.Passed && isoNpcRes.FailedStage == CaretakerPreflightStage.Isolation,
            "negative: rejects purification creepHeartData contamination at Isolation stage");

        var isoInteract = CreateValidCaretakerReader();
        isoInteract.Npcs[CreepHeartCaretakerPolicy.CaretakerNpcGuid] = new CaretakerNpcSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerNpcGuid,
            EntityGuid = CreepHeartCaretakerPolicy.CaretakerEntityGuid,
            ControllerGuid = CreepHeartCaretakerPolicy.CaretakerControllerGuid,
            TeamGuid = CaretakerTeamGuid,
            InteractionGuid = 999999L,
        };
        Check(!CreepHeartCaretakerPolicy.Verify(isoInteract).Passed,
            "negative: rejects non-zero InteractionGuid (purification interaction leakage)");

        var isoView = CreateValidCaretakerReader();
        isoView.Views[CaretakerViewGuid] = new CaretakerViewSnapshot
        {
            ViewGuid = CaretakerViewGuid,
            ExistsInSimulation = true,
            WrapperLoaded = true,
            PrefabResolved = true,
            PrefabName = CreepHeartCaretakerPolicy.PurificationCreepHeartViewName,
            AvatarName = CreepHeartCaretakerPolicy.ExpectedAvatarName,
        };
        var isoViewRes = CreepHeartCaretakerPolicy.Verify(isoView);
        Check(!isoViewRes.Passed && isoViewRes.FailedStage == CaretakerPreflightStage.Isolation,
            "negative: rejects ordinary creepHeartView prefab contamination");

        // 3. Negative: Generic vs Humanoid mismatch, missing AI actions, missing derivative spawns, bad avatar
        var humNpc = CreateValidCaretakerReader();
        humNpc.Npcs[CreepHeartCaretakerPolicy.CaretakerNpcGuid] = new CaretakerNpcSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerNpcGuid,
            IsHumanoid = true,
            EntityGuid = CreepHeartCaretakerPolicy.CaretakerEntityGuid,
            ControllerGuid = CreepHeartCaretakerPolicy.CaretakerControllerGuid,
            TeamGuid = CaretakerTeamGuid,
        };
        Check(!CreepHeartCaretakerPolicy.Verify(humNpc).Passed, "negative: rejects Humanoid NPC on Generic Caretaker path");

        var humCtrl = CreateValidCaretakerReader();
        humCtrl.Controllers[CreepHeartCaretakerPolicy.CaretakerControllerGuid] = new CaretakerControllerSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerControllerGuid,
            IsHumanoid = true,
            MainWeaponGuid = 123L,
            ActionGuids = humCtrl.Controllers[CreepHeartCaretakerPolicy.CaretakerControllerGuid].ActionGuids,
        };
        Check(!CreepHeartCaretakerPolicy.Verify(humCtrl).Passed, "negative: rejects Humanoid controller/weapons on Generic path");

        var missingSuicide = CreateValidCaretakerReader();
        missingSuicide.Controllers[CreepHeartCaretakerPolicy.CaretakerControllerGuid] = new CaretakerControllerSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerControllerGuid,
            ActionGuids = new[] { CascadeActionGuid, SetupActionGuid, CreepHeartCaretakerPolicy.CaretakerBlowActionGuid, HitReactionGuid },
        };
        Check(!CreepHeartCaretakerPolicy.Verify(missingSuicide).Passed, "negative: rejects missing Caretaker Suicide AI action");

        var missingSkeeto = CreateValidCaretakerReader();
        missingSkeeto.Actions[CreepHeartCaretakerPolicy.CaretakerSuicideActionGuid] = new CaretakerActionSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerSuicideActionGuid,
            Name = "suicide",
        };
        Check(!CreepHeartCaretakerPolicy.Verify(missingSkeeto).Passed, "negative: rejects missing npcRabbitSkeeto spawn ref");

        var missingTentacle = CreateValidCaretakerReader();
        missingTentacle.Actions[CreepHeartCaretakerPolicy.CaretakerBlowActionGuid] = new CaretakerActionSnapshot
        {
            Guid = CreepHeartCaretakerPolicy.CaretakerBlowActionGuid,
            Name = "blow",
        };
        Check(!CreepHeartCaretakerPolicy.Verify(missingTentacle).Passed, "negative: rejects missing tentaclePopupEntityData spawn ref");

        var wrongAvatar = CreateValidCaretakerReader();
        wrongAvatar.Views[CaretakerViewGuid] = new CaretakerViewSnapshot
        {
            ViewGuid = CaretakerViewGuid,
            ExistsInSimulation = true,
            WrapperLoaded = true,
            PrefabResolved = true,
            IsRootInstantiated = true,
            PrefabName = CreepHeartCaretakerPolicy.ExpectedViewPrefabName,
            AvatarName = "wrongAvatar",
        };
        Check(!CreepHeartCaretakerPolicy.Verify(wrongAvatar).Passed, "negative: rejects wrong active avatar name");

        // 4. State machine: safety gating, single-consumption, world/gen binding, suicide + derivative remaining count, early clear
        var sm = new CaretakerSandboxStateMachine();
        sm.ResetForNewSession(10, new IntPtr(1001), new IntPtr(2002));

        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(1, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(ready: false), out string rPending)
              && rPending == "excavation-mode-not-confirmed-ready",
            "negative: rejects pending / unconfirmed ExcavationMode session");
        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(2, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(offline: false), out _),
            "negative: rejects non-offline session");
        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(3, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(players: 2), out _),
            "negative: rejects multiplayer session");
        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(4, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(verified: false), out _),
            "negative: rejects unverified frame");
        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(5, CaretakerRequestKind.SoloSpawn, 9), MakeCtx(gen: 10), out _),
            "negative: rejects stale SessionGeneration");
        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(6, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(storagePtr: 9999), out _),
            "negative: rejects cross-world StoragePointer mismatch");

        Check(sm.TryBeginConsumeRequest(new CaretakerSimRequest(7, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(), out _),
            "positive: accepts confirmed ready + offline solo + verified + matching world request");
        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(7, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(), out string rDup)
              && rDup == "request-already-consumed",
            "negative: rejects duplicate RequestId consumption");

        Check(sm.RecordSpawned(10, 50001UL) && sm.Status == "solo_active",
            "positive: RecordSpawned marks solo_active");
        Check(!sm.TryBeginConsumeRequest(new CaretakerSimRequest(8, CaretakerRequestKind.SoloSpawn, 10), MakeCtx(), out string rCap)
              && rCap == "solo-active-cap-reached",
            "negative: enforces max 1 active solo Caretaker");

        // Simulate suicide -> npcRabbitSkeeto spawned, Caretaker dies, Skeeto remains alive
        const ulong nativePurificationHeart = 88888UL;
        const ulong skeetoEntity = 50002UL;
        const ulong tentacleEntity = 50003UL;
        Check(sm.RecordDerivative(skeetoEntity) && sm.RecordDerivative(tentacleEntity),
            "positive: tracks npcRabbitSkeeto and tentaclePopup derivatives");
        Check(!sm.IsTrackedEntity(nativePurificationHeart) && sm.IsTrackedEntity(skeetoEntity),
            "positive: strictly isolates native purification entity from tracked Caretaker set");

        var aliveSet = new HashSet<ulong> { nativePurificationHeart, skeetoEntity }; // primary dead, tentacle ended, skeeto still alive!
        bool done1 = sm.PruneAndCheckCompleted(raw => aliveSet.Contains(raw), raw => aliveSet.Contains(raw));
        Check(!done1 && sm.Active != null && sm.Active.PrimaryDeadOrGone && sm.Active.RemainingAliveCount == 1 && sm.Status == "solo_active",
            "positive: primary suicide keeps RemainingAliveCount=1 while npcRabbitSkeeto survives");

        aliveSet.Remove(skeetoEntity);
        bool done2 = sm.PruneAndCheckCompleted(raw => aliveSet.Contains(raw), raw => aliveSet.Contains(raw));
        Check(done2 && sm.Active == null && sm.Status == "solo_passed",
            "positive: clearing remaining npcRabbitSkeeto closes solo_passed with RemainingAliveCount=0");

        // Early clear while primary alive must record solo_cleared, not solo_passed, and only return tracked entities
        sm.ResetForNewSession(11, new IntPtr(1001), new IntPtr(2002));
        sm.RecordSpawned(11, 60001UL);
        sm.RecordDerivative(60002UL);
        ulong[] cleared = sm.TakeEntitiesToClear();
        Check(cleared.Length == 2 && Array.IndexOf(cleared, nativePurificationHeart) < 0 && sm.Status == "solo_cleared",
            "negative/positive: early clear records solo_cleared (not solo_passed) and never touches native entities");

        Console.WriteLine($"SUMMARY: {_checks} checks, {_failures} failures.");
        return _failures == 0 ? 0 : 1;
    }
}
