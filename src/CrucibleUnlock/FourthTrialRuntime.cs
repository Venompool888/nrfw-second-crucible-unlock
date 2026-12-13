using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Registers a private BossRush playlist for the Fourth Trial statue.
    // Classic route: Entry 0 = Broken Vow (executionerBossFight), Entry 1 = Native Reward Room.
    // T-089 Keepers route (offline games only, chosen per game in OnInit):
    // Entry 0 = Keepers council boss room (BossC + darakBossFight), Entry 1 = Broken Vow (BossC + executionerBossFight), Entry 2 = Native Reward Room.
    // T-043: readiness is decided from the CURRENT Frame's content only. Online, the
    // private playlist in a Frame is a rebuilt copy (equal content, new native object),
    // so object identity and InstanceDataStorage pointers are never consulted.
    internal static class FourthTrialRuntime
    {
        // Process scope: hook installed (cleared only by an installation failure or shutdown).
        private static volatile bool _enabled;
        // Game scope: set by each InitializeContentSystem.OnInit (before the first frame of a
        // game) and re-armed by the next game's OnInit. Never written by a simulation callback.
        private static volatile bool _initialized;
        private static int _generation;
        private static TrialContentOptions _options = TrialContentOptions.Strict;
        private static string _onlineCopyFailure;
        // GC root for the playlists this game created. Never read by readiness.
        private static readonly List<InfiniteDungeonPlaylist> CreatedPlaylists = new List<InfiniteDungeonPlaylist>();
        private static readonly TrialPlaylistSpec ClassicSpec = TrialReadinessSpecs.FourthPlaylist();
        private static readonly TrialDependency[] ClassicDependencies = TrialReadinessSpecs.FourthStaticDependencies();
        private static readonly TrialPlaylistSpec KeepersSpec = TrialReadinessSpecs.FourthKeepersPlaylist();
        private static readonly TrialDependency[] KeepersDependencies = TrialReadinessSpecs.FourthKeepersStaticDependencies();
        // Game scope, like _options: chosen by each InitializeContentSystem.OnInit before the
        // first frame of the game. Never written by a simulation callback.
        private static volatile bool _keepersRoute;
        private static FourthTrialResolvedPlan _activePlan;
        private static TrialPlaylistSpec _activeSpec = ClassicSpec;
        private static TrialDependency[] _activeDependencies = ClassicDependencies;
        // T-089: decides the route of one game from its fresh Frame (set once at startup).
        // Null or false keeps the classic one-floor route.
        internal static Func<Frame, bool> KeepersRouteProbe;
        private static TrialPlaylistSpec Spec => _activeSpec ?? (_keepersRoute ? KeepersSpec : ClassicSpec);
        private static TrialDependency[] Dependencies => _activeDependencies ?? (_keepersRoute ? KeepersDependencies : ClassicDependencies);
        private static readonly TrialReadinessCache Cache = new TrialReadinessCache();
        private static readonly TrialReadinessLogGate LogGate = new TrialReadinessLogGate();

        // Installed, this game's OnInit succeeded and its online-copy self-test passed.
        internal static bool Enabled => _enabled && _initialized && Volatile.Read(ref _onlineCopyFailure) == null;

        internal static void Install()
        {
            var owner = new PatchOwner("NRFW.CrucibleUnlock.FourthTrialRuntime");
            try
            {
                // T-089: Priority.Low (200) runs this postfix after ThirdTrialRuntime.AfterInit whatever the
                // patch order, because the Keepers route needs this game's restored enemy assets.
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(FourthTrialRuntime), postfix: nameof(AfterInit), priority: 200);
                _initialized = false;
                _keepersRoute = false;
                Volatile.Write(ref _options, TrialContentOptions.Strict);
                Volatile.Write(ref _onlineCopyFailure, null);
                Cache.Clear();
                LogGate.Reset();
                _enabled = true;
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        // InitializeContentSystem.OnInit runs only from QuantumGame.OnGameStart on a
        // fresh Frame (a late joiner runs it before the snapshot is applied). Every game
        // re-runs the registration, whatever happened in an earlier game.
        private static void AfterInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            _initialized = false;
            CreatedPlaylists.Clear(); // Drop the previous game's managed roots; the native DB owns its assets.
            Interlocked.Increment(ref _generation);
            Cache.Clear();
            LogGate.Reset();
            FourthKeepersRuntime.ResetGame();
            BossRoomEncounterRuntime.ResetGame();
            try
            {
                _activePlan = ResolvePlanForGame(__0, out bool keepersRoute);
                _keepersRoute = keepersRoute;
                _activeSpec = TrialReadinessSpecs.FourthCustomPlaylist(_activePlan);
                _activeDependencies = TrialReadinessSpecs.FourthCustomStaticDependencies(_activePlan);
                EnsurePlaylist(__0);
                var check = OnlineCopyCheck(__0);
                var options = check.Ok ? check.Options : TrialContentOptions.Strict;
                var local = EvaluateContent(__0, options);
                if (local.State != TrialFrameReadiness.Ready)
                    throw new InvalidOperationException("Fourth trial content check failed after registration: " +
                        local.State + " field=" + local.Field);
                Volatile.Write(ref _options, options);
                Volatile.Write(ref _onlineCopyFailure, check.Ok ? null : check.Field ?? "unknown");
                _initialized = true;
                if (check.Ok)
                    TrialRepairLog.Write("[fourth-trial] SIMULATION READY: " + DescribeActiveRoute() + "; source=" +
                        FourthTrialPolicy.PrivatePlaylistGuid + "; readiness=Frame content; digest=" + local.Digest +
                        "; predicate=" + options.Name);
                else
                    TrialRepairLog.Write("[fourth-trial] SIMULATION REGISTERED but the fourth trial is closed on every Frame of this game: " +
                        "ONLINE-COPY CHECK FAILED field=" + check.Field + "; digest=" + local.Digest);
            }
            catch (Exception error)
            {
                FailInit(error);
            }
        }

        private static FourthTrialResolvedPlan ResolvePlanForGame(Frame f, out bool keepersRoute)
        {
            keepersRoute = false;
            bool isOffline = false;
            try { isOffline = f.Game != null && f.Game.IsOffline; }
            catch (Exception) { }

            if (!isOffline)
            {
                var onlinePlan = FourthTrialOpeningConfigPolicy.ResolvePlan(null, isOffline: false,
                    keepersAvailable: KeepersRouteProbe != null, null, out string onlineNote);
                TrialRepairLog.Write("[fourth-trial] route=classic (" + onlineNote + ")");
                return onlinePlan;
            }

            var config = FourthTrialConfigRuntime.GetCurrentOrReload(
                msg => TrialRepairLog.Write(msg),
                warn => TrialRepairLog.Write("[fourth-config] WARN " + warn));

            var plan = FourthTrialOpeningConfigPolicy.ResolvePlan(
                config,
                isOffline: true,
                keepersAvailable: KeepersRouteProbe != null,
                FourthTrialBossApi.TryCreateRegisteredPreset,
                out string note);

            if (!string.IsNullOrEmpty(note))
                TrialRepairLog.Write("[fourth-trial] config note: " + note);

            if (plan.RouteKind == FourthTrialRouteKind.KeepersCouncil)
            {
                keepersRoute = ProbeKeepersRoute(f);
                if (!keepersRoute)
                {
                    TrialRepairLog.Write("[fourth-trial] Keepers route probe returned false; falling back to classic Broken Vow");
                    return FourthTrialOpeningConfigPolicy.ResolvePlan(
                        new FourthTrialOpeningConfig { Enabled = true, Preset = "broken_vow", IncludeBrokenVow = false },
                        isOffline: true, keepersAvailable: false, null, out _);
                }
                return plan;
            }

            if (plan.RouteKind == FourthTrialRouteKind.CustomBossRoom && plan.CustomEncounterSpec != null)
            {
                try
                {
                    RequireAsset<InfiniteDungeonFloorData>(f, plan.OpeningFloorGuid);
                    if (plan.OpeningNuggetGuids != null)
                        foreach (long n in plan.OpeningNuggetGuids) RequireAsset<NuggetData>(f, n);
                    BossRoomEncounterRuntime.PrepareGame(f, new[] { plan.CustomEncounterSpec });
                    TrialRepairLog.Write("[fourth-trial] route=custom preset=" + plan.PresetKey +
                        " id=" + plan.CustomEncounterSpec.Id +
                        " members=" + (plan.CustomEncounterSpec.Members?.Length ?? 0) +
                        " includeBrokenVow=" + plan.IncludeBrokenVow);
                    return plan;
                }
                catch (Exception ex)
                {
                    BossRoomEncounterRuntime.ResetGame();
                    TrialRepairLog.Write("[fourth-trial] custom preset '" + plan.PresetKey + "' unavailable (" +
                        ex.Message + "); falling back to line default");
                    return FallbackToDefaultOffline(f, out keepersRoute);
                }
            }

            if (plan.RouteKind == FourthTrialRouteKind.NativeBossNugget)
            {
                try
                {
                    RequireAsset<InfiniteDungeonFloorData>(f, plan.OpeningFloorGuid);
                    if (plan.OpeningNuggetGuids != null)
                        foreach (long n in plan.OpeningNuggetGuids) RequireAsset<NuggetData>(f, n);
                    TrialRepairLog.Write("[fourth-trial] route=native-boss preset=" + plan.PresetKey +
                        " includeBrokenVow=" + plan.IncludeBrokenVow);
                    return plan;
                }
                catch (Exception ex)
                {
                    TrialRepairLog.Write("[fourth-trial] native preset '" + plan.PresetKey + "' missing dependency (" +
                        ex.Message + "); falling back to line default");
                    return FallbackToDefaultOffline(f, out keepersRoute);
                }
            }

            return plan;
        }

        private static FourthTrialResolvedPlan FallbackToDefaultOffline(Frame f, out bool keepersRoute)
        {
            keepersRoute = ProbeKeepersRoute(f);
            if (keepersRoute)
            {
                return FourthTrialOpeningConfigPolicy.ResolvePlan(
                    new FourthTrialOpeningConfig { Enabled = true, Preset = "keepers", IncludeBrokenVow = true },
                    isOffline: true, keepersAvailable: true, null, out _);
            }
            return FourthTrialOpeningConfigPolicy.ResolvePlan(
                new FourthTrialOpeningConfig { Enabled = true, Preset = "broken_vow", IncludeBrokenVow = false },
                isOffline: true, keepersAvailable: false, null, out _);
        }

        private static string DescribeActiveRoute()
        {
            var plan = _activePlan;
            if (plan == null || plan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow)
                return "Broken Vow 1-boss direct BossRush + native reward";
            if (plan.RouteKind == FourthTrialRouteKind.KeepersCouncil)
                return plan.IncludeBrokenVow
                    ? "Keepers council boss room + Broken Vow 2-floor BossRush + native reward"
                    : "Keepers council boss room 1-floor BossRush + native reward";
            return "Custom opening boss (" + plan.PresetKey + "/" + plan.EncounterId + ")" +
                (plan.IncludeBrokenVow ? " + Broken Vow" : "") + " BossRush + native reward";
        }

        // The probe registers the Keepers assets of this game. Any failure means the classic route.
        private static bool ProbeKeepersRoute(Frame f)
        {
            var probe = KeepersRouteProbe;
            if (probe == null) return false;
            try { return probe(f); }
            catch (Exception error)
            {
                TrialRepairLog.Write("[fourth-trial] Keepers route probe failed; classic route for this game: " + error);
                return false;
            }
        }

        private static void EnsurePlaylist(Frame f)
        {
            var plan = _activePlan ?? FourthTrialOpeningConfigPolicy.ResolvePlan(null, false, false, null, out _);
            var found = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
            if (found != null)
            {
                // Equal content is ours, whatever object holds it. Strict predicate: this
                // game's self-test has not run yet, and the decision must not depend on
                // what an earlier game on this peer chose.
                var existing = TrialFrameReadinessPolicy.EvaluatePlaylist(TrialFrameContent.ReadPlaylist(found), Spec,
                    TrialContentOptions.Strict, out string field);
                if (TrialFrameReadinessPolicy.DecideExisting(existing) != TrialExistingAssetDecision.Accept)
                    throw new InvalidOperationException("Fourth trial private playlist GUID collision: field=" + field);
                TrialRepairLog.Write("[fourth-trial] private playlist already in this Frame with equal content; adopted without a second AddAsset");
                return;
            }

            var original = f.Context.ResourceManager.GetAsset(new AssetGuid { Value = FourthTrialPolicy.TemplatePlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>()
                ?? throw new InvalidOperationException("Second trial playlist template missing.");
            var serializer = f.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(
                serializer, IAssetSerializerExtensions.AssetToByteArray(serializer, original));
            var copy = copies?.Length == 1 ? copies[0]?.TryCast<InfiniteDungeonPlaylist>() : null;
            if (copy == null || copy.Pointer == original.Pointer || copy.Entries == null ||
                copy.Entries.Count != FourthTrialPolicy.ExpectedTemplateEntries)
                throw new InvalidOperationException("Fourth trial playlist deep clone failed.");

            var reward = copy.Entries[copy.Entries.Count - 1];
            if (!reward.RandomizedFromType || (int)reward.FloorType != 4)
                throw new InvalidOperationException("Second trial reward entry changed.");

            RequireAsset<WorldSpawnPointData>(f, FourthTrialPolicy.SpawnPointGuid);

            var entries = new Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry>();
            if (plan.RouteKind != FourthTrialRouteKind.ClassicBrokenVow &&
                plan.OpeningNuggetGuids != null && plan.OpeningNuggetGuids.Length > 0)
            {
                long openingFloor = plan.OpeningFloorGuid != 0 ? plan.OpeningFloorGuid : FourthTrialPolicy.BossFloorGuid;
                RequireAsset<InfiniteDungeonFloorData>(f, openingFloor);
                var openingNuggets = new Il2CppStructArray<AssetRefNuggetData>(plan.OpeningNuggetGuids.Length);
                for (int i = 0; i < plan.OpeningNuggetGuids.Length; ++i)
                {
                    RequireAsset<NuggetData>(f, plan.OpeningNuggetGuids[i]);
                    openingNuggets[i] = new AssetRefNuggetData { Id = new AssetGuid { Value = plan.OpeningNuggetGuids[i] } };
                }
                entries.Add(new InfiniteDungeonPlaylistEntry
                {
                    RandomizedFromType = false,
                    FloorType = (InfiniteDungeonFloorType)4,
                    SpecificFloor = new AssetRefInfiniteDungeonFloorData
                    {
                        Id = new AssetGuid { Value = openingFloor }
                    },
                    Nuggets = openingNuggets
                });
            }

            if (plan.RouteKind == FourthTrialRouteKind.ClassicBrokenVow || plan.IncludeBrokenVow)
            {
                RequireAsset<InfiniteDungeonFloorData>(f, FourthTrialPolicy.BossFloorGuid);
                RequireAsset<NuggetData>(f, FourthTrialPolicy.ExecutionerNuggetGuid);
                var nuggets = new Il2CppStructArray<AssetRefNuggetData>(1);
                nuggets[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = FourthTrialPolicy.ExecutionerNuggetGuid } };
                entries.Add(new InfiniteDungeonPlaylistEntry
                {
                    RandomizedFromType = false,
                    FloorType = (InfiniteDungeonFloorType)4,
                    SpecificFloor = new AssetRefInfiniteDungeonFloorData
                    {
                        Id = new AssetGuid { Value = FourthTrialPolicy.BossFloorGuid }
                    },
                    Nuggets = nuggets
                });
            }
            entries.Add(reward);

            copy.Entries = entries;
            copy.PlaylistType = (InfiniteDungeonPlaylistType)2; // BossRush
            copy.SpawnPoint = new AssetRefWorldSpawnPointData { Id = new AssetGuid { Value = FourthTrialPolicy.SpawnPointGuid } };
            copy.RespiteRoomRange = default;
            copy.Path = Spec.Path;
            copy.Guid = new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid };
            if (!MatchesPlaylist(copy))
                throw new InvalidOperationException("Prepared fourth trial private playlist mismatch.");

            copy.Guid = default;
            CreatedPlaylists.Add(copy);
            f.AddAsset(copy, new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
            // OnInit-only readback on the fresh Frame: AddAsset must have stored this object.
            var readback = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid })
                ?.TryCast<InfiniteDungeonPlaylist>();
            if (readback?.Pointer != copy.Pointer || !MatchesPlaylist(readback))
                throw new InvalidOperationException("Fourth trial private playlist readback failed.");
        }

        private static T RequireAsset<T>(Frame f, long guid) where T : AssetObject =>
            f.FindAsset<AssetObject>(new AssetGuid { Value = guid })?.TryCast<T>()
            ?? throw new InvalidOperationException("Missing fourth trial dependency " + typeof(T).Name + ":" + guid);

        private static bool MatchesPlaylist(InfiniteDungeonPlaylist p) =>
            TrialFrameReadinessPolicy.EvaluatePlaylist(TrialFrameContent.ReadPlaylist(p), Spec,
                TrialContentOptions.Strict, out _) == TrialFrameReadiness.Ready;

        // T-043 self-test: the private playlist must keep every compared field through the
        // game's asset serializer, the same path Frame snapshots take. On failure (or an
        // exception) the fourth trial reads Foreign (online-copy) on EVERY Frame of this
        // game, original objects and rebuilt copies alike, for every peer of this build.
        private static TrialOnlineCopyCheck OnlineCopyCheck(Frame f)
        {
            try
            {
                var live = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
                var copy = TrialFrameContent.ReadPlaylist(TrialFrameContent.RoundTrip(f, live));
                long missing = TrialFrameContent.FirstMissingDependency(f, Dependencies);
                var check = TrialFrameReadinessPolicy.CheckOnlineCopy(
                    o => TrialFrameReadinessPolicy.Evaluate(copy, Spec, missing, null, null, o));
                var options = check.Ok ? check.Options : TrialContentOptions.Strict;
                string liveDigest = EvaluateContent(f, options).Digest;
                if (check.Ok)
                    TrialRepairLog.Write("[fourth-trial] ONLINE-COPY CHECK ok" +
                        (check.PathDropped ? " (AssetObject.Path not kept by the asset serializer; Path dropped from the content predicate)" : "") +
                        "; digest=" + liveDigest +
                        (check.Copy.Digest != liveDigest ? "; WARNING copyDigest=" + check.Copy.Digest + " differs outside the predicate" : ""));
                else
                    TrialRepairLog.Write("[fourth-trial] ONLINE-COPY CHECK FAILED field=" + check.Field +
                        "; the fourth trial reads Foreign (online-copy) on every Frame of this game, offline included, on every peer of this build");
                return check;
            }
            catch (Exception error)
            {
                TrialRepairLog.Write("[fourth-trial] ONLINE-COPY CHECK FAILED exception=" + error.GetType().Name + ": " + error.Message +
                    "; the fourth trial reads Foreign (online-copy) on every Frame of this game, offline included");
                return new TrialOnlineCopyCheck { Ok = false, Field = "exception:" + error.GetType().Name };
            }
        }

        private static TrialReadinessResult EvaluateContent(Frame frame, TrialContentOptions options)
        {
            var playlist = TrialFrameContent.ReadPlaylist(
                frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid }));
            long missing = playlist == null ? 0 : TrialFrameContent.FirstMissingDependency(frame, Dependencies);
            return TrialFrameReadinessPolicy.Evaluate(playlist, Spec, missing, null, null, options);
        }

        // Simulation-side readiness. Inputs: the Frame's content, plus "installed" and this
        // game's OnInit result (success, online-copy self-test, Path option), all fixed before
        // the first frame of the game. No simulation callback writes any of them.
        // Memoized per (generation, Number, IsVerified); a new OnInit starts a new generation.
        internal static TrialReadinessResult Evaluate(Frame frame)
        {
            if (frame == null) return TrialReadinessResult.Sealed;
            bool verified = frame.IsVerified;
            int number = frame.Number;
            bool installed = _enabled, initialized = _initialized;
            int generation = Volatile.Read(ref _generation);
            bool live = installed && initialized;
            if (live && Cache.TryGet(generation, number, verified, out var cached)) return cached;
            var result = TrialModuleGate.Decide(installed, initialized, Volatile.Read(ref _onlineCopyFailure),
                () => EvaluateContent(frame, Volatile.Read(ref _options)));
            if (live) Cache.Store(generation, number, verified, result);
            if (verified) LogState(number, result);
            return result;
        }

        internal static bool IsFrameReady(Frame frame) =>
            frame != null && Evaluate(frame).State == TrialFrameReadiness.Ready;

        internal static InfiniteDungeonPlaylist ResolveReadyPlaylist(Frame f) =>
            IsFrameReady(f)
                ? f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid }).Cast<InfiniteDungeonPlaylist>()
                : null;

        // Verified frames only; one record per state change.
        private static void LogState(int frameNumber, TrialReadinessResult result)
        {
            if (!LogGate.ShouldLog(result.LogKey)) return;
            string text;
            if (result.IsSealed)
                text = "SEALED: fourth-trial module unavailable on this peer for this game (not installed, or this game's OnInit failed); offering fails closed";
            else if (result.State == TrialFrameReadiness.Ready)
                text = "READY (content) private " + DescribeActiveRoute() +
                    " matches by content; digest=" + result.Digest +
                    "; predicate=" + result.Options.Name;
            else if (result.State == TrialFrameReadiness.Absent)
                text = "WAIT (absent) private fourth-trial playlist is not in this Frame; offering fails closed";
            else if (result.Field != null && result.Field.StartsWith("online-copy:", StringComparison.Ordinal))
                text = "FOREIGN (online-copy self-test failed) field=" + result.Field +
                    "; closed on every Frame of this game for every peer of this build";
            else
                text = "FOREIGN (content mismatch) field=" + result.Field + "; digest=" + result.Digest +
                    "; offering fails closed (every player needs the same Crucible Unlock build)";
            TrialRepairLog.Write("[fourth-entry] " + text + "; frame=" + frameNumber + "; step=" +
                FourthTrialPolicy.FourthStepGuid + "; source=" + FourthTrialPolicy.PrivatePlaylistGuid);
        }

        // This game's OnInit failed on this peer: closed until the next game's OnInit.
        // Fixed before the first frame; if other players initialized, this peer differs.
        private static void FailInit(Exception error)
        {
            _initialized = false;
            Cache.Clear();
            TrialRepairLog.Write("[fourth-trial] UNAVAILABLE for this game on this peer (OnInit failed); fourth entrance closed " +
                "until the next game's OnInit. If other players initialized, THIS PEER MAY DESYNC: " + error);
        }

        // Installation failure (ModMain): process scope, before any game.
        internal static void Fail(string reason)
        {
            if (!_enabled) return;
            _enabled = false;
            Cache.Clear();
            TrialRepairLog.Write("[fourth-trial] UNAVAILABLE; fourth entrance sealed: " + reason);
        }

        internal static void StopWithoutNativeReads() => _enabled = false;
    }
}
