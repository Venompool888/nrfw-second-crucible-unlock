using System;
using System.Collections.Generic;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Runtime orchestrator for T-050 Crucible expansion modules:
    //   - Module A: infiniteDungeonArenaF1 FloorType 0 (Unknown) -> 2 (Arena)
    //   - Module B: Weight=0 real-logic Crucible boons (+ verified safe skip-floor boons)
    //   - Module C1: Fifth Trial BossHorde QDB integrity verification & per-Frame readiness
    //   - Module C2: Keepers 3-Boss KeepersBossAiCoordinatorData construction + Bounty Elites verification
    internal static class CrucibleExpansionRuntime
    {
        internal const string OwnerId = "NRFW.CrucibleUnlock.ExpansionRuntime";

        private static PatchOwner _harmony;
        private static CrucibleExpansionConfig _config = new CrucibleExpansionConfig();
        private static volatile bool _enabled;
        private static readonly HashSet<IntPtr> FifthTrialReadyStorages = new HashSet<IntPtr>();
        private static readonly Dictionary<IntPtr, KeepersBossAiCoordinatorData> OwnedKeepersCoordinators =
            new Dictionary<IntPtr, KeepersBossAiCoordinatorData>();

        internal static bool Enabled => _enabled;
        internal static CrucibleExpansionConfig Config => _config;

        internal static void Configure(CrucibleExpansionConfig config)
        {
            _config = (config ?? new CrucibleExpansionConfig()).Clone();
        }

        internal static void Install()
        {
            if (_harmony != null) throw new InvalidOperationException("Crucible expansion runtime is already installed.");
            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(CrucibleExpansionRuntime), postfix: nameof(AfterInit));
                KeepersCouncilRuntime.Install();
                _harmony = owner;
                _enabled = true;
                TrialRepairLog.Write("[crucible-expansion] installed runtime init bridge; arenaF1=" + _config.EnableArenaF1 +
                    "; hiddenBoons=" + _config.EnableHiddenBoons + "; skipBoons=" + _config.EnableSkipFloorBoons +
                    "; fifthTrial=" + _config.EnableFifthTrial + "; keepers=" + _config.EnableKeepersCoordinator +
                    "; bountyElites=" + _config.EnableBountyElitesExpansion);
            }
            catch
            {
                _enabled = false;
                KeepersCouncilRuntime.StopWithoutNativeReads();
                owner.UnpatchSelf();
                throw;
            }
        }

        private static void AfterInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;

            KeepersCouncilRuntime.ResetSessionState(__0);

            // Isolate each module so a failure in one expansion feature never compromises
            // existing trials or sibling T-050 modules.
            if (_config.EnableArenaF1)
            {
                try { ApplyArenaF1(__0); }
                catch (Exception e) { TrialRepairLog.Write("[expansion-arena-f1] ERROR: " + e.GetType().Name + ": " + e.Message); }
            }

            if (_config.EnableHiddenBoons || _config.EnableSkipFloorBoons)
            {
                try { ApplyHiddenBoons(__0); }
                catch (Exception e) { TrialRepairLog.Write("[expansion-boons] ERROR: " + e.GetType().Name + ": " + e.Message); }
            }

            if (_config.EnableFifthTrial)
            {
                try
                {
                    VerifyFifthTrialDependencies(__0);
                    if (__0.InstanceDataStorage != null)
                        FifthTrialReadyStorages.Add(__0.InstanceDataStorage.Pointer);
                }
                catch (Exception e)
                {
                    TrialRepairLog.Write("[fifth-trial] UNAVAILABLE; fifth entrance sealed for this Frame: " + e.GetType().Name + ": " + e.Message);
                }
            }

            if (_config.EnableKeepersCoordinator || _config.EnableBountyElitesExpansion)
            {
                try { VerifyBountyElitesMetadata(__0); }
                catch (Exception e) { TrialRepairLog.Write("[expansion-bounty-elites] ERROR: " + e.GetType().Name + ": " + e.Message); }
            }

            if (_config.EnableKeepersCoordinator)
            {
                try { EnsureKeepersCoordinator(__0); }
                catch (Exception e) { TrialRepairLog.Write("[expansion-keepers] ERROR: " + e.GetType().Name + ": " + e.Message); }
            }
        }

        private static void ApplyArenaF1(Frame f)
        {
            var floor = f.Context.ResourceManager.GetAsset(new AssetGuid { Value = ArenaF1Policy.ArenaF1FloorGuid })
                ?.TryCast<InfiniteDungeonFloorData>();
            if (floor == null)
                throw new InvalidOperationException("Missing infiniteDungeonArenaF1FloorData asset: " + ArenaF1Policy.ArenaF1FloorGuid);

            int current = (int)floor.FloorType;
            if (ArenaF1Policy.IsActivated(ArenaF1Policy.ArenaF1FloorGuid, current))
            {
                TrialRepairLog.Write("[expansion-arena-f1] ALREADY ACTIVE FloorType=2 (Arena); guid=" + ArenaF1Policy.ArenaF1FloorGuid);
                return;
            }
            if (!ArenaF1Policy.ShouldPatchFloorType(_config.EnableArenaF1, ArenaF1Policy.ArenaF1FloorGuid, current))
            {
                TrialRepairLog.Write("[expansion-arena-f1] SKIPPED unexpected FloorType=" + current + "; guid=" + ArenaF1Policy.ArenaF1FloorGuid);
                return;
            }

            floor.FloorType = (InfiniteDungeonFloorType)ArenaF1Policy.FloorTypeArena;
            int readback = (int)floor.FloorType;
            if (!ArenaF1Policy.IsActivated(ArenaF1Policy.ArenaF1FloorGuid, readback))
                throw new InvalidOperationException("ArenaF1 FloorType readback mismatch: " + readback);

            TrialRepairLog.Write("[expansion-arena-f1] ACTIVATED FloorType 0->2 (Arena); guid=" + ArenaF1Policy.ArenaF1FloorGuid +
                "; chunk=" + ArenaF1Policy.ArenaF1ChunkGuid + "; moreFireballs=" + ArenaF1Policy.MoreFireballsNuggetGuid);
        }

        private static void ApplyHiddenBoons(Frame f)
        {
            int combatRestored = 0, reviveRestored = 0, skipRestored = 0, alreadyActive = 0, missing = 0;
            for (int i = 0; i < HiddenBoonPolicy.Whitelist.Length; ++i)
            {
                var spec = HiddenBoonPolicy.Whitelist[i];
                if (!HiddenBoonPolicy.ShouldEnableGroup(spec.Group, _config.EnableHiddenBoons, _config.EnableSkipFloorBoons))
                    continue;

                var boon = f.Context.ResourceManager.GetAsset(new AssetGuid { Value = spec.Guid })?.TryCast<BoonData>();
                if (boon == null)
                {
                    ++missing;
                    TrialRepairLog.Write("[expansion-boons] MISSING boon=" + spec.Name + " (" + spec.Guid + ")");
                    continue;
                }

                long currentRaw = boon.Weight.RawValue;
                if (currentRaw > 0L)
                {
                    ++alreadyActive;
                    continue;
                }

                if (!HiddenBoonPolicy.TryGetRestoredWeightRaw(spec.Guid, _config.EnableHiddenBoons, _config.EnableSkipFloorBoons, currentRaw, out long targetRaw))
                    continue;

                boon.Weight = FP.FromRaw(targetRaw);
                if (boon.Weight.RawValue != targetRaw)
                    throw new InvalidOperationException("Boon weight readback mismatch for " + spec.Name);

                if (spec.Group == HiddenBoonGroup.CoreCombat) ++combatRestored;
                else if (spec.Group == HiddenBoonGroup.Revive) ++reviveRestored;
                else if (spec.Group == HiddenBoonGroup.SkipFloor) ++skipRestored;
            }

            TrialRepairLog.Write("[expansion-boons] RESTORED combat=" + combatRestored + "; revive=" + reviveRestored +
                "; skip=" + skipRestored + "; alreadyActive=" + alreadyActive + "; missing=" + missing +
                "; excludedShells=" + HiddenBoonPolicy.ExcludedBoonGuids.Length);
        }

        private static void VerifyFifthTrialDependencies(Frame f)
        {
            var playlist = f.Context.ResourceManager.GetAsset(new AssetGuid { Value = FifthTrialPolicy.FifthPlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>()
                ?? throw new InvalidOperationException("Missing infiniteDungeonFifthStatuePlaylist: " + FifthTrialPolicy.FifthPlaylistGuid);

            if (playlist.Entries == null || playlist.Entries.Count != FifthTrialPolicy.ExpectedPlaylistEntries)
                throw new InvalidOperationException("Unexpected fifth playlist entry count: " + (playlist.Entries?.Count ?? -1));

            var entry0 = playlist.Entries[0];
            var entry1 = playlist.Entries[1];
            long entry0Nugget = entry0?.Nuggets != null && entry0.Nuggets.Length == 1 ? entry0.Nuggets[0].Id.Value : 0L;
            if (!FifthTrialPolicy.ValidateShippedPlaylist(
                playlist.Guid.Value,
                (int)playlist.PlaylistType,
                playlist.SpawnPoint.Id.Value,
                playlist.Entries.Count,
                entry0 == null || entry0.RandomizedFromType,
                entry0?.SpecificFloor.Id.Value ?? 0L,
                entry0Nugget,
                entry1 != null && entry1.RandomizedFromType,
                entry1 != null ? (int)entry1.FloorType : -1))
            {
                throw new InvalidOperationException("Fifth playlist QDB invariant validation failed.");
            }

            RequireAsset<InfiniteDungeonFloorData>(f, FifthTrialPolicy.BossFloorGuid);
            RequireAsset<NuggetData>(f, FifthTrialPolicy.BossRushHordeNuggetGuid);
            RequireAsset<WorldSpawnPointData>(f, FifthTrialPolicy.SpawnPointGuid);
            RequireAsset<InfiniteDungeonHordePlaylistRuleDirectorStrategyData>(f, FifthTrialPolicy.RuleDirectorStrategyGuid);
            RequireAsset<EnemyWaveSpawnerData>(f, FifthTrialPolicy.WaveSpawnerDataGuid);

            int verifiedDirectors = 0;
            for (int i = 0; i < FifthTrialPolicy.BossDirectors.Length; ++i)
            {
                var spec = FifthTrialPolicy.BossDirectors[i];
                var strategy = RequireAsset<BossBattleDirectorStrategyData>(f, spec.StrategyGuid);
                if (strategy.ZoneGuid != spec.ZoneGuid)
                    throw new InvalidOperationException("BossHorde strategy zone mismatch for " + spec.Name + ": " + strategy.ZoneGuid);
                ++verifiedDirectors;
            }

            TrialRepairLog.Write("[fifth-trial] SIMULATION READY: BossHorde 7-boss gauntlet verified; playlist=" +
                FifthTrialPolicy.FifthPlaylistGuid + "; ruleDirector=" + FifthTrialPolicy.RuleDirectorStrategyGuid +
                "; bossDirectors=" + verifiedDirectors + "/" + FifthTrialPolicy.ExpectedBossCount);
        }

        private static void EnsureKeepersCoordinator(Frame f)
        {
            var existing = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid });
            if (existing != null)
            {
                if (!OwnedKeepersCoordinators.ContainsKey(existing.Pointer))
                    throw new InvalidOperationException("Keepers coordinator private GUID collision.");
                return;
            }

            for (int i = 0; i < KeepersCoordinatorPolicy.RequiredKeepersAssetGuids.Length; ++i)
            {
                long guid = KeepersCoordinatorPolicy.RequiredKeepersAssetGuids[i];
                if (FindAssetSafe(f, guid) == null)
                    throw new InvalidOperationException("Missing Keepers dependency asset: " + guid);
            }

            var parameters = KeepersCoordinatorPolicy.CreateDefaultParameters();
            if (!KeepersCoordinatorPolicy.ValidateParameters(parameters, out string validationError))
                throw new InvalidOperationException("Keepers coordinator parameter error: " + validationError);

            var data = BuildKeepersCoordinatorData(parameters);
            OwnedKeepersCoordinators.Add(data.Pointer, data);
            f.AddAsset(data, new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid });

            var readback = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid })
                ?.TryCast<KeepersBossAiCoordinatorData>();
            if (readback == null || readback.Pointer != data.Pointer ||
                readback.KeepersBlink.Id.Value != parameters.KeepersBlinkGuid ||
                readback.GreatSwordDash.Id.Value != parameters.GreatSwordDashGuid ||
                readback.SwordShieldDash.Id.Value != parameters.SwordShieldDashGuid ||
                readback.SwordShieldGrab.Id.Value != parameters.SwordShieldGrabGuid)
            {
                throw new InvalidOperationException("Keepers coordinator readback verification failed.");
            }

            TrialRepairLog.Write("[expansion-keepers] COORDINATOR READY guid=" + KeepersCoordinatorPolicy.PrivateCoordinatorGuid +
                "; bossBattleType=" + KeepersCoordinatorPolicy.BossBattleTypeKeepers +
                "; blink=" + parameters.KeepersBlinkGuid +
                "; gsDash=" + parameters.GreatSwordDashGuid +
                "; ssDash=" + parameters.SwordShieldDashGuid +
                "; grab=" + parameters.SwordShieldGrabGuid);
        }

        internal static bool IsCoordinatorAssetReady(Frame frame)
        {
            if (!_enabled || frame?.DynamicAssetDB == null) return false;
            var data = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid })
                ?.TryCast<KeepersBossAiCoordinatorData>();
            return data != null && OwnedKeepersCoordinators.ContainsKey(data.Pointer);
        }

        internal static bool UpdateKeepersCoordinatorForLiveCouncil(
            Frame frame,
            FPVector3 arenaCenter,
            long swordShield1PureId,
            long swordShield2PureId,
            long greatSwordPureId)
        {
            if (!_enabled || frame == null || !_config.EnableKeepersCoordinator) return false;
            EnsureKeepersCoordinator(frame);

            var parameters = KeepersCoordinatorPolicy.CreateDefaultParameters(
                swordShield1PureId,
                swordShield2PureId,
                greatSwordPureId,
                arenaCenter.X.RawValue,
                arenaCenter.Y.RawValue,
                arenaCenter.Z.RawValue);
            if (!KeepersCoordinatorPolicy.ValidateParameters(parameters, out string error))
            {
                TrialRepairLog.Write("[expansion-keepers] LIVE UPDATE REJECTED: " + error);
                return false;
            }

            var data = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid })
                ?.TryCast<KeepersBossAiCoordinatorData>();
            if (data == null || !OwnedKeepersCoordinators.ContainsKey(data.Pointer))
                return false;

            ApplyParametersToCoordinator(data, parameters);
            return true;
        }

        // Reusable runtime binder for attaching KeepersBossAiCoordinatorData to a live 3-Keeper encounter.
        internal static bool TryBindKeepersCoordinator(
            Frame frame,
            BossBattleDirectorStrategyData strategy,
            long swordShield1PureId,
            long swordShield2PureId,
            long greatSwordPureId,
            FPVector3 arenaCenter)
        {
            if (!_enabled || frame == null || strategy == null) return false;
            long sourcePlaylist = InfiniteDungeonAPI.IsCrucibleRunInProgress(frame)
                ? InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value
                : 0L;
            if (!KeepersCoordinatorPolicy.ShouldAllowCoordinatorBinding(_config.EnableKeepersCoordinator, sourcePlaylist))
                return false;

            var parameters = KeepersCoordinatorPolicy.CreateDefaultParameters(
                swordShield1PureId,
                swordShield2PureId,
                greatSwordPureId,
                arenaCenter.X.RawValue,
                arenaCenter.Y.RawValue,
                arenaCenter.Z.RawValue);
            if (!KeepersCoordinatorPolicy.ValidateParameters(parameters, out string error))
            {
                TrialRepairLog.Write("[expansion-keepers] BIND REJECTED: " + error);
                return false;
            }

            var data = frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid })
                ?.TryCast<KeepersBossAiCoordinatorData>();
            if (data == null || !OwnedKeepersCoordinators.ContainsKey(data.Pointer))
                return false;

            ApplyParametersToCoordinator(data, parameters);
            strategy.BossBattleType = (BossBattleType)KeepersCoordinatorPolicy.BossBattleTypeKeepers;
            strategy.CreateAiCoordinator = true;
            strategy.AiCoordinatorData = new AssetRefAiCoordinatorData
            {
                Id = new AssetGuid { Value = KeepersCoordinatorPolicy.PrivateCoordinatorGuid }
            };

            TrialRepairLog.Write("[expansion-keepers] BOUND strategy=" + strategy.Guid.Value +
                "; ss1=" + swordShield1PureId + "; ss2=" + swordShield2PureId + "; gs=" + greatSwordPureId);
            return true;
        }

        private static KeepersBossAiCoordinatorData BuildKeepersCoordinatorData(KeepersCoordinatorParameters p)
        {
            var data = new KeepersBossAiCoordinatorData
            {
                Path = KeepersCoordinatorPolicy.CoordinatorPath,
            };
            ApplyParametersToCoordinator(data, p);
            return data;
        }

        private static void ApplyParametersToCoordinator(KeepersBossAiCoordinatorData data, KeepersCoordinatorParameters p)
        {
            data.KeeperSwordShield1 = new PureRefNpcInstanceData { Id = new PureId(p.KeeperSwordShield1PureId) };
            data.KeeperSwordShield2 = new PureRefNpcInstanceData { Id = new PureId(p.KeeperSwordShield2PureId) };
            data.KeeperGreatSword = new PureRefNpcInstanceData { Id = new PureId(p.KeeperGreatSwordPureId) };
            data.ArenaCenter = new FPVector3
            {
                X = FP.FromRaw(p.ArenaCenterXRaw),
                Y = FP.FromRaw(p.ArenaCenterYRaw),
                Z = FP.FromRaw(p.ArenaCenterZRaw),
            };
            data.ArenaRadius = FP.FromRaw(p.ArenaRadiusRaw);
            data.KeepersBlink = new AssetRefActionData { Id = new AssetGuid { Value = p.KeepersBlinkGuid } };
            data.GreatSwordDash = new AssetRefActionData { Id = new AssetGuid { Value = p.GreatSwordDashGuid } };
            data.SwordShieldDash = new AssetRefActionData { Id = new AssetGuid { Value = p.SwordShieldDashGuid } };
            data.DashCooldown = new FPVector2
            {
                X = FP.FromRaw(p.DashCooldownMinRaw),
                Y = FP.FromRaw(p.DashCooldownMaxRaw),
            };
            data.DashDistFromTarget = FP.FromRaw(p.DashDistFromTargetRaw);
            data.SwordShieldGrab = new AssetRefPairedActionData { Id = new AssetGuid { Value = p.SwordShieldGrabGuid } };
            data.SwordShieldGrabOffsetZ = FP.FromRaw(p.SwordShieldGrabOffsetZRaw);
            data.GreatSwordGrabReleaseWindow = new FPVector2
            {
                X = FP.FromRaw(p.GreatSwordGrabReleaseMinRaw),
                Y = FP.FromRaw(p.GreatSwordGrabReleaseMaxRaw),
            };
        }

        private static void VerifyBountyElitesMetadata(Frame f)
        {
            int verified = 0;
            for (int i = 0; i < KeepersCoordinatorPolicy.BountyElites.Length; ++i)
            {
                var spec = KeepersCoordinatorPolicy.BountyElites[i];
                if (!KeepersCoordinatorPolicy.ValidateBountyElite(spec, out string err))
                    throw new InvalidOperationException("Bounty elite metadata invalid (" + spec.Key + "): " + err);

                RequireAsset<AssetObject>(f, spec.NpcGuid);
                RequireAsset<AssetObject>(f, spec.EntityDataGuid);
                RequireAsset<AssetObject>(f, spec.ControllerGuid);
                RequireAsset<AssetObject>(f, spec.ViewDataGuid);
                RequireAsset<AssetObject>(f, spec.SignatureVfxGuid);
                if (spec.SignatureProjectileGuid > 0L)
                    RequireAsset<AssetObject>(f, spec.SignatureProjectileGuid);
                RequireAsset<AssetObject>(f, spec.LootSourceGuid);
                ++verified;
            }

            TrialRepairLog.Write("[expansion-bounty-elites] VERIFIED count=" + verified + "/" +
                KeepersCoordinatorPolicy.BountyElites.Length + "; activeInjection=" + _config.EnableBountyElitesExpansion);
        }

        private static AssetObject FindAssetSafe(Frame f, long guid)
        {
            var ag = new AssetGuid { Value = guid };
            return f.DynamicAssetDB?.FindAsset(ag) ?? f.Context?.ResourceManager?.GetAsset(ag);
        }

        private static T RequireAsset<T>(Frame f, long guid) where T : AssetObject =>
            FindAssetSafe(f, guid)?.TryCast<T>()
            ?? throw new InvalidOperationException("Missing expansion dependency " + typeof(T).Name + ":" + guid);

        internal static bool IsFifthTrialFrameReady(Frame frame)
        {
            if (!_enabled || !_config.EnableFifthTrial || frame?.InstanceDataStorage == null)
                return false;
            return FifthTrialReadyStorages.Contains(frame.InstanceDataStorage.Pointer);
        }

        internal static InfiniteDungeonPlaylist ResolveReadyFifthPlaylist(Frame frame)
        {
            if (!IsFifthTrialFrameReady(frame)) return null;
            return frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = FifthTrialPolicy.FifthPlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>();
        }

        internal static void Fail(string reason)
        {
            if (!_enabled) return;
            _enabled = false;
            TrialRepairLog.Write("[crucible-expansion] UNAVAILABLE: " + reason);
        }

        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            KeepersCouncilRuntime.StopWithoutNativeReads();
        }
    }
}
