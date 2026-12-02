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
        private static TrialSession _verified, _deferred;
        private static Func<bool> _authorized;
        // Revoke only our in-memory edits, never inventory, world flags or a persisted reward.
        private static readonly List<Action<Frame>> RestoreValues = new();
        private static int _restoreErrors;
        private static readonly Dictionary<IntPtr, KeepersBossAiCoordinatorData> OwnedKeepersCoordinators =
            new Dictionary<IntPtr, KeepersBossAiCoordinatorData>();

        internal static bool Enabled => _enabled && _authorized?.Invoke() == true;
        internal static CrucibleExpansionConfig Config => _config;

        internal static void Configure(CrucibleExpansionConfig config)
        {
            _config = (config ?? new CrucibleExpansionConfig()).Clone();
        }

        internal static void Install(Func<bool> authorized)
        {
            if (_harmony != null) throw new InvalidOperationException("Crucible expansion runtime is already installed.");
            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(CrucibleExpansionRuntime), postfix: nameof(AfterInit));
                TrialRepairLog.Patch(owner, typeof(EndOfFrameSystem), "Update", new[] { typeof(Frame) }, typeof(CrucibleExpansionRuntime), postfix: nameof(DeferredInit));
                _authorized = authorized;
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
                owner.UnpatchSelf();
                throw;
            }
        }

        private static void AfterInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            _verified = _deferred = null;
            OwnedKeepersCoordinators.Clear();
            FifthTrialEntry.ResetProgress();
            if (!_enabled) return;
            try
            {
                RestoreOwnedValues(__0);
                var session = TrialSession.For(__0);
                if (session == null) return;
                if (!Enabled) { _deferred = session; return; }
                Initialize(__0, session);
            }
            catch (Exception e) { TrialRepairLog.Write("[crucible-expansion] init failed: " + e.Message); }
        }

        private static void DeferredInit(Frame __0)
        {
            if (_deferred == null && RestoreValues.Count == 0) return;
            try
            {
                if (!Enabled)
                {
                    if (RestoreValues.Count != 0 && __0.IsVerified) { _verified = null; RestoreOwnedValues(__0); }
                    return;
                }
                if (_deferred == null || !__0.IsVerified || TrialSession.For(__0) != _deferred) return;
                var session = _deferred;
                _deferred = null;
                Initialize(__0, session);
            }
            catch (Exception e) { _deferred = null; TrialRepairLog.Write("[crucible-expansion] deferred init failed: " + e.Message); }
        }

        private static void RestoreOwnedValues(Frame frame)
        {
            for (int i = RestoreValues.Count - 1; i >= 0; --i)
            {
                try { RestoreValues[i](frame); }
                catch (Exception e) { if (++_restoreErrors <= 3) TrialRepairLog.Write("[crucible-expansion] revoke failed: " + e.Message); }
            }
            if (RestoreValues.Count != 0) TrialRepairLog.Write("[crucible-expansion] revoked owned overrides; checked=" + RestoreValues.Count);
            RestoreValues.Clear();
        }

        private static void Initialize(Frame __0, TrialSession session)
        {
            if (__0.InstanceDataStorage == null) { TrialRepairLog.Write("[crucible-expansion] WAIT no frame storage"); return; }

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
                    VerifyFifthTrialDependencies(__0, true);
                    _verified = session;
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

            RestoreValues.Add(frame =>
            {
                if (frame.Context.ResourceManager.GetAsset(new AssetGuid {Value=ArenaF1Policy.ArenaF1FloorGuid})?.Pointer == floor.Pointer && (int)floor.FloorType == ArenaF1Policy.FloorTypeArena)
                    floor.FloorType = (InfiniteDungeonFloorType)current;
            });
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

                RestoreValues.Add(frame =>
                {
                    if (frame.Context.ResourceManager.GetAsset(new AssetGuid {Value=spec.Guid})?.Pointer == boon.Pointer && boon.Weight.RawValue == targetRaw)
                        boon.Weight = FP.FromRaw(currentRaw);
                });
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

        private static InfiniteDungeonPlaylist VerifyFifthTrialDependencies(Frame f, bool log)
        {
            if (f.InstanceDataStorage == null) throw new InvalidOperationException("No current frame storage");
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

            if (log) TrialRepairLog.Write("[fifth-trial] SIMULATION READY: BossHorde 7-boss gauntlet verified; playlist=" +
                FifthTrialPolicy.FifthPlaylistGuid + "; ruleDirector=" + FifthTrialPolicy.RuleDirectorStrategyGuid +
                "; bossDirectors=" + verifiedDirectors + "/" + FifthTrialPolicy.ExpectedBossCount);
            return playlist;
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

            OwnedKeepersCoordinators.Add(data.Pointer, data);
            TrialRepairLog.Write("[expansion-keepers] COORDINATOR READY guid=" + KeepersCoordinatorPolicy.PrivateCoordinatorGuid +
                "; bossBattleType=" + KeepersCoordinatorPolicy.BossBattleTypeKeepers +
                "; blink=" + parameters.KeepersBlinkGuid +
                "; gsDash=" + parameters.GreatSwordDashGuid +
                "; ssDash=" + parameters.SwordShieldDashGuid +
                "; grab=" + parameters.SwordShieldGrabGuid);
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
            if (!Enabled || frame == null || strategy == null) return false;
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
            return ResolveReadyFifthPlaylist(frame) != null;
        }

        internal static InfiniteDungeonPlaylist ResolveReadyFifthPlaylist(Frame frame)
        {
            if (!Enabled || !_config.EnableFifthTrial || _verified == null || TrialSession.For(frame) != _verified) return null;
            try { return VerifyFifthTrialDependencies(frame, false); }
            catch (Exception e) { _verified = null; TrialRepairLog.Write("[fifth-trial] validation revoked: " + e.Message); return null; }
        }

        internal static void Fail(string reason)
        {
            if (!_enabled) return;
            _enabled = false;
            TrialRepairLog.Write("[crucible-expansion] UNAVAILABLE: " + reason);
        }

        internal static void StopWithoutNativeReads() => _enabled = false;
    }
}
