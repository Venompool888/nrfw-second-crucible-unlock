using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Registers a private BossRush playlist for the Fourth Trial statue:
    // Entry 0 = Broken Vow (executionerBossFight), Entry 1 = Native Reward Room.
    // T-043: readiness is decided from the CURRENT Frame's content only. Online, the
    // private playlist in a Frame is a rebuilt copy (equal content, new native object),
    // so object identity and InstanceDataStorage pointers are never consulted.
    internal static class FourthTrialRuntime
    {
        private static volatile bool _enabled;
        private static volatile bool _initialized;
        private static int _generation;
        private static TrialContentOptions _options = TrialContentOptions.Strict;
        // GC root for the playlists this process created. Never read by readiness.
        private static readonly List<InfiniteDungeonPlaylist> CreatedPlaylists = new List<InfiniteDungeonPlaylist>();
        private static readonly TrialPlaylistSpec Spec = TrialReadinessSpecs.FourthPlaylist();
        private static readonly TrialDependency[] Dependencies = TrialReadinessSpecs.FourthStaticDependencies();
        private static readonly TrialReadinessCache Cache = new TrialReadinessCache();
        private static readonly TrialReadinessLogGate LogGate = new TrialReadinessLogGate();

        internal static bool Enabled => _enabled;

        internal static void Install()
        {
            var owner = new PatchOwner("NRFW.CrucibleUnlock.FourthTrialRuntime");
            try
            {
                TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, typeof(FourthTrialRuntime), postfix: nameof(AfterInit));
                _initialized = false;
                Volatile.Write(ref _options, TrialContentOptions.Strict);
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
        // fresh Frame (a late joiner runs it before the snapshot is applied).
        private static void AfterInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            try
            {
                EnsurePlaylist(__0);
                var options = OnlineCopyCheck(__0);
                var local = EvaluateContent(__0, options);
                if (local.State != TrialFrameReadiness.Ready)
                    throw new InvalidOperationException("Fourth trial content check failed after registration: " +
                        local.State + " field=" + local.Field);
                Volatile.Write(ref _options, options);
                Interlocked.Increment(ref _generation);
                Cache.Clear();
                LogGate.Reset();
                _initialized = true;
                TrialRepairLog.Write("[fourth-trial] SIMULATION READY: Broken Vow 1-boss direct BossRush + native reward; source=" +
                    FourthTrialPolicy.PrivatePlaylistGuid + "; readiness=Frame content; digest=" + local.Digest +
                    "; predicate=" + options.Name);
            }
            catch (Exception error)
            {
                Fail("Initialization failed: " + error);
            }
        }

        private static void EnsurePlaylist(Frame f)
        {
            var found = f.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid });
            if (found != null)
            {
                // Same rule as the readiness check: equal content is ours, whatever object holds it.
                var existing = TrialFrameReadinessPolicy.EvaluatePlaylist(TrialFrameContent.ReadPlaylist(found), Spec,
                    Volatile.Read(ref _options), out string field);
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

            RequireAsset<InfiniteDungeonFloorData>(f, FourthTrialPolicy.BossFloorGuid);
            RequireAsset<NuggetData>(f, FourthTrialPolicy.ExecutionerNuggetGuid);
            RequireAsset<WorldSpawnPointData>(f, FourthTrialPolicy.SpawnPointGuid);

            var nuggets = new Il2CppStructArray<AssetRefNuggetData>(1);
            nuggets[0] = new AssetRefNuggetData { Id = new AssetGuid { Value = FourthTrialPolicy.ExecutionerNuggetGuid } };

            var entries = new Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry>();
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
            entries.Add(reward);

            copy.Entries = entries;
            copy.PlaylistType = (InfiniteDungeonPlaylistType)2; // BossRush
            copy.SpawnPoint = new AssetRefWorldSpawnPointData { Id = new AssetGuid { Value = FourthTrialPolicy.SpawnPointGuid } };
            copy.RespiteRoomRange = default;
            copy.Path = FourthTrialPolicy.Path;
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
        // game's asset serializer, the same path Frame snapshots take. Logged; on failure the
        // online Frames read Foreign and the fourth offering fails closed (offline unaffected).
        private static TrialContentOptions OnlineCopyCheck(Frame f)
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
                        "; online Frames would read Foreign and the fourth offering fails closed online; offline is unaffected");
                return options;
            }
            catch (Exception error)
            {
                TrialRepairLog.Write("[fourth-trial] ONLINE-COPY CHECK FAILED exception=" + error.GetType().Name + ": " + error.Message +
                    "; offline is unaffected");
                return TrialContentOptions.Strict;
            }
        }

        private static TrialReadinessResult EvaluateContent(Frame frame, TrialContentOptions options)
        {
            var playlist = TrialFrameContent.ReadPlaylist(
                frame.DynamicAssetDB.FindAsset(new AssetGuid { Value = FourthTrialPolicy.PrivatePlaylistGuid }));
            long missing = playlist == null ? 0 : TrialFrameContent.FirstMissingDependency(frame, Dependencies);
            return TrialFrameReadinessPolicy.Evaluate(playlist, Spec, missing, null, null, options);
        }

        // Simulation-side readiness. Inputs: the Frame's content, plus "installed, OnInit
        // succeeded, not sealed", which is fixed before the first frame (a seal is only
        // ever set from a verified frame). Memoized per (generation, Number, IsVerified).
        internal static TrialReadinessResult Evaluate(Frame frame)
        {
            if (frame == null) return TrialReadinessResult.Sealed;
            bool verified = frame.IsVerified;
            int number = frame.Number;
            if (!_enabled || !_initialized)
            {
                if (verified) LogState(number, TrialReadinessResult.Sealed);
                return TrialReadinessResult.Sealed;
            }
            int generation = Volatile.Read(ref _generation);
            if (Cache.TryGet(generation, number, verified, out var cached)) return cached;
            var result = EvaluateContent(frame, Volatile.Read(ref _options));
            Cache.Store(generation, number, verified, result);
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
                text = "SEALED: fourth-trial module unavailable on this peer (installation/OnInit failed or a verified-frame error); offering fails closed";
            else if (result.State == TrialFrameReadiness.Ready)
                text = "READY (content) private Broken Vow BossRush matches by content; digest=" + result.Digest +
                    "; predicate=" + result.Options.Name;
            else if (result.State == TrialFrameReadiness.Absent)
                text = "WAIT (absent) private fourth-trial playlist is not in this Frame; offering fails closed";
            else
                text = "FOREIGN (content mismatch) field=" + result.Field + "; digest=" + result.Digest +
                    "; offering fails closed (every player needs the same Crucible Unlock build)";
            TrialRepairLog.Write("[fourth-entry] " + text + "; frame=" + frameNumber + "; step=" +
                FourthTrialPolicy.FourthStepGuid + "; source=" + FourthTrialPolicy.PrivatePlaylistGuid);
        }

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
