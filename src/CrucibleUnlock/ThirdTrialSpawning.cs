using System;
using System.Threading;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.StreamingGraph;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // The official dynamic spawner chooses a source NPC and all of its position,
    // difficulty, patrol and ownership arguments before entering Spawn. Replacing
    // only npcDataRef keeps those native decisions and native entity lifecycle.
    internal static class ThirdTrialSpawning
    {
        private const string OwnerId = "NRFW.CrucibleUnlock.ThirdTrialSpawning";
        private static PatchOwner _harmony;
        private static ThirdTrialCatalog _catalog;
        private static volatile bool _enabled;
        private static long _reportedProfiles;
        private static long _reportedResults;
        private static int _reportedLogError;
        private static int _reportedBlocks;
        private static volatile bool _componentLayoutVerified;

        internal static void Install(Action<string> log, Action<string> error)
        {
            if (log == null) throw new ArgumentNullException(nameof(log));
            if (error == null) throw new ArgumentNullException(nameof(error));
            if (_harmony != null) throw new InvalidOperationException("Third-trial spawn hook is already installed.");
            var catalog = ThirdTrialCatalog.LoadEmbedded();
            if (catalog == null || catalog.Stages == null || catalog.Stages.Length != 7)
                throw new InvalidOperationException("Third-trial spawn catalog requires seven dual-enemy rooms.");
            var harmony = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(harmony, typeof(DynamicNpcSpawnerData), "Spawn",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(AssetRefNpcData), typeof(FPVector3),
                        typeof(FP), typeof(EnemyDifficulty), typeof(long), typeof(string) },
                    typeof(ThirdTrialSpawning), prefix: nameof(BeforeSpawn), postfix: nameof(AfterSpawn), returnType: typeof(EntityRef));
                _catalog = catalog;
                _harmony = harmony;
                _reportedProfiles = 0;
                _reportedResults = 0;
                _reportedLogError = 0;
                _reportedBlocks = 0;
                _enabled = true;
                log("[third-spawn] native DynamicNpcSpawnerData.Spawn hook installed; 7 dual-enemy arena layers scoped (14 profiles)");
            }
            catch (Exception installError)
            {
                _enabled = false;
                _catalog = null;
                _harmony = null;
                try { harmony.UnpatchSelf(); }
                catch (Exception rollbackError) { throw new AggregateException(installError, rollbackError); }
                throw;
            }
        }

        // Harmony's ordinal arguments are the native Spawn arguments. In particular
        // __2 is an 8-byte AssetRefNpcData value, never an Il2Cpp array wrapper.
        private static bool BeforeSpawn(Frame __0, EntityRef __1, ref AssetRefNpcData __2, ref EntityRef __result)
        {
            if (!_enabled || __0 == null || !CrucibleOnlineGate.IsAllowed(__0)) return true;
            bool privateSource = false;
            string phase = "source-playlist";
            EntityRef origin = default;
            try
            {
                privateSource = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value == ThirdTrialPolicy.PlaylistGuid;
                if (!privateSource) return true;

                // Native Create returns a NEW NPC spawner here. Its identity scope
                // points at the content source, and its integration group is copied
                // from that source before Spawn. SpawnerData on the new component
                // is populated only after Spawn returns, so scope comes from origin.
                phase = "new-integration-group";
                if (!__0.Has<IntegrationGroupComponent>(__1))
                    return Block(__0, ref __result, "new NPC spawner integration component missing");
                phase = "component-layout";
                VerifyIntegrationGroupLayout();
                phase = "new-owner";
                var group = ReadIntegrationGroup(__0, __1);
                var owner = group.StreamingNodeDataIndex.Get(__0);
                if (owner == null) return Block(__0, ref __result, "integration streaming node missing");

                // RuntimeStreamingNodeRef is the source of ownership even while the
                // next room is preloaded and GetCurrentFloor still names this room.
                phase = "owner-ancestry";
                RuntimeStreamingNode nugget = null, bucket = null, chunk = null;
                var node = owner;
                for (int depth = 0; node != null && depth < 16; ++depth, node = node.Parent)
                {
                    if (node.Kind == StreamingNodeKind.Chunk) { chunk = node; break; }
                    if (node.Kind == StreamingNodeKind.Bucket) bucket = node;
                    if (node.Kind == StreamingNodeKind.Nugget) nugget = node;
                }
                if (chunk == null)
                {
                    if (node == null && bucket == null && nugget == null &&
                        (owner.Kind == StreamingNodeKind.Root || owner.Kind == StreamingNodeKind.World || owner.Kind == StreamingNodeKind.Area))
                        return true; // An above-chunk owner with no arena ancestor.
                    return Block(__0, ref __result, "spawner chunk ancestry missing");
                }
                if (chunk.Id.Value == 0) return Block(__0, ref __result, "spawner chunk identity missing");
                ThirdTrialStage stage = null;
                int stageIndex = -1;
                for (int i = 0; i < _catalog.Stages.Length; i++)
                    if (_catalog.Stages[i].ChunkGuid == chunk.Id.Value) { stage = _catalog.Stages[i]; stageIndex = i; break; }
                if (stage == null) return true; // Third-trial reward / entrance content.

                phase = "new-components";
                bool hasNpcSpawner = __0.Has<DynamicNpcSpawnerComponent>(__1);
                bool hasIdentity = __0.Has<IdentityComponent>(__1);
                if (!hasNpcSpawner || !hasIdentity)
                    return Block(__0, ref __result, "new NPC spawner components missing; npc=" + hasNpcSpawner + "; identity=" + hasIdentity);
                phase = "component-layout";
                VerifyComponentLayout();
                phase = "identity-scope";
                origin = ReadIdentityScope(__0, __1);
                if (origin.Raw == 0 || origin.Raw == __1.Raw)
                    return Block(__0, ref __result, "new NPC spawner identity has invalid source scope");
                phase = "source-components";
                bool hasSourceSpawner = __0.Has<DynamicSpawnerComponent>(origin);
                bool hasSourceGroup = __0.Has<IntegrationGroupComponent>(origin);
                if (!hasSourceSpawner || !hasSourceGroup)
                    return Block(__0, ref __result, "source spawner components missing; dynamic=" + hasSourceSpawner +
                        "; integration=" + hasSourceGroup);
                phase = "source-owner";
                var sourceGroup = ReadIntegrationGroup(__0, origin);
                var sourceOwner = sourceGroup.StreamingNodeDataIndex.Get(__0);
                if (sourceOwner == null) return Block(__0, ref __result, "source integration streaming node missing");
                if (group.IntegrationId != sourceGroup.IntegrationId || owner.Id.Value != sourceOwner.Id.Value ||
                    owner.Entity.Raw != sourceOwner.Entity.Raw)
                    return Block(__0, ref __result, "new/source spawner integration ownership mismatch");

                // The group may point at a parent node; where nugget/bucket nodes
                // occur in its ancestry, require the manifest identities too.
                if ((bucket != null && bucket.Id.Value != stage.BucketGuid) ||
                    (nugget != null && nugget.Id.Value != stage.NuggetGuid))
                    return Block(__0, ref __result, "selected arena spawned from unexpected content: bucket=" +
                        (bucket?.Id.Value ?? 0) + "; nugget=" + (nugget?.Id.Value ?? 0));

                phase = "source-component";
                var sourceDataRef = ReadSourceSpawnerRef(__0, origin);
                phase = "source-data; index=" + sourceDataRef.m_index;
                long spawnerGuid = sourceDataRef.Get(__0)?.Guid ?? 0;
                // The native index is keyed by the integration ID assigned to
                // this content group. This checks the current ID-to-node mapping
                // directly, without assuming the node-state field has already
                // been refreshed for every possible owner kind.
                phase = "native-owner-map; spawner=" + spawnerGuid + "; integration=" + group.IntegrationId;
                var integrationSystem = __0.GetSystem<IntegrationStreamingSystem>();
                var mappedOwner = integrationSystem?.TryGetIntegrationNodeById(__0, group.IntegrationId);
                bool integrationMapsToOwner = mappedOwner != null && mappedOwner.Id.Value == owner.Id.Value &&
                    mappedOwner.Entity.Raw == owner.Entity.Raw;
                phase = "generated-entry; chunk=" + stage.ChunkGuid;
                bool entryMatches = GeneratedEntryMatches(__0, stage);
                var decision = ThirdTrialSpawningPolicy.Decide(ThirdTrialPolicy.PlaylistGuid,
                    ThirdTrialPolicy.PlaylistGuid, chunk.Id.Value, stage.ChunkGuid,
                    bucket?.Id.Value ?? 0, stage.BucketGuid, nugget?.Id.Value ?? 0, stage.NuggetGuid,
                    group.IntegrationId, integrationMapsToOwner,
                    spawnerGuid, stage.SpawnerGuids, entryMatches);
                if (decision == ThirdTrialSpawnDecision.Pass) return true;
                if (decision == ThirdTrialSpawnDecision.Block)
                    return Block(__0, ref __result, "combat spawner scope mismatch; chunk=" + stage.ChunkGuid +
                        "; nugget=" + stage.NuggetGuid + "; spawner=" + spawnerGuid +
                        "; integration=" + group.IntegrationId + "; mappedOwner=" + integrationMapsToOwner +
                        "; generatedEntry=" + entryMatches);
                string profileKey = stage.ResolveProfileKey(spawnerGuid);
                int profileIndex = FindProfileIndex(profileKey);
                phase = "restored-readiness; profile=" + profileKey;
                if (profileIndex < 0 || profileIndex >= 32 || !ThirdTrialRuntime.IsFrameReady(__0) ||
                    !ThirdTrialRuntime.TryGetNpc(__0, profileKey, out var replacement))
                    return Block(__0, ref __result, "restored NPC not ready for " + profileKey);
                __2 = replacement;
                try
                {
                    bool verified = __0.IsVerified;
                    long mask = 1L << (profileIndex + (verified ? 32 : 0));
                    if ((Interlocked.Or(ref _reportedProfiles, mask) & mask) == 0)
                        TrialRepairLog.Write("[third-spawn] REPLACED source=" + origin.Raw + "; new=" + __1.Raw +
                            "; spawner=" + spawnerGuid + "; profile=" + profileKey + "; NPC=" + replacement.Id.Value +
                            "; verified=" + verified);
                }
                catch (Exception error) { ReportLogError("replacement", error); }
                return true;
            }
            catch (Exception exception)
            {
                if (!privateSource) return true;
                return Block(__0, ref __result, "native spawn scope error: phase=" + phase + "; new=" + __1.Raw +
                    "; source=" + origin.Raw + "; " + exception);
            }
        }

        private static int FindProfileIndex(string key)
        {
            var profiles = EnemyRestorationRuntime.Catalog?.Profiles;
            if (profiles == null || string.IsNullOrEmpty(key)) return -1;
            for (int i = 0; i < profiles.Length; ++i)
                if (string.Equals(profiles[i]?.Key, key, StringComparison.Ordinal)) return i;
            return -1;
        }

        private static void AfterSpawn(Frame __0, EntityRef __1, AssetRefNpcData __2, ref EntityRef __result)
        {
            if (!_enabled || __0 == null || !CrucibleOnlineGate.IsAllowed(__0)) return;
            try
            {
                if (InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value != ThirdTrialPolicy.PlaylistGuid) return;
                var profiles = EnemyRestorationRuntime.Catalog?.Profiles;
                if (profiles == null) return;
                int index = -1;
                for (int i = 0; i < profiles.Length; i++)
                    if (profiles[i].NpcGuid == __2.Id.Value) { index = i; break; }
                if (index < 0 || index >= 32 || !__0.Has<DynamicNpcSpawnerComponent>(__1)) return;
                bool verified = __0.IsVerified;
                long mask = 1L << (index + (verified ? 32 : 0));
                if ((Volatile.Read(ref _reportedResults) & mask) != 0) return;
                VerifyComponentLayout();
                long storedNpc = ReadStoredNpcRef(__0, __1).Id.Value;
                if ((Interlocked.Or(ref _reportedResults, mask) & mask) != 0) return;
                TrialRepairLog.Write("[third-spawn] RESULT expectedNpc=" + __2.Id.Value + "; storedNpc=" + storedNpc +
                    "; entity=" + __result.Raw + "; verified=" + verified);
            }
            catch (Exception error) { ReportLogError("result", error); }
        }

        private static void ReportLogError(string stage, Exception error)
        {
            if (Interlocked.Exchange(ref _reportedLogError, 1) != 0) return;
            try { TrialRepairLog.Write("[third-spawn] LOGERROR " + stage + ": " + error); }
            catch { } // Diagnostics never change the native result or runtime control.
        }

        private static unsafe void VerifyIntegrationGroupLayout()
        {
            if (_componentLayoutVerified) return;
            IntegrationGroupComponent group = default;
            if (sizeof(IntegrationGroupComponent) != 8 || IntegrationGroupComponent.SIZE != 8 ||
                (byte*)&group.IntegrationId - (byte*)&group != 0 ||
                (byte*)&group.StreamingNodeDataIndex - (byte*)&group != 4)
                throw new InvalidOperationException("Native integration group layout mismatch.");
        }

        internal static unsafe void VerifyComponentLayout()
        {
            if (_componentLayoutVerified) return;
            VerifyIntegrationGroupLayout();
            IdentityComponent identity = default;
            if (sizeof(IdentityComponent) != 24 || IdentityComponent.SIZE != 24 ||
                sizeof(EntityRef) != 8 || sizeof(DynamicSpawnerDataRef) != 4 || sizeof(AssetRefNpcData) != 8 ||
                DynamicSpawnerComponent.SIZE != 32 || DynamicNpcSpawnerComponent.SIZE != 80 ||
                (byte*)&identity.Scope - (byte*)&identity != 8)
                throw new InvalidOperationException("Native spawner component layout mismatch.");
            _componentLayoutVerified = true;
        }

        // These are official AOT specializations. Get returns an UNBOXED component
        // pointer, not a CLR wrapper or IL2CPP object; never construct a class at it.
        internal static unsafe EntityRef ReadIdentityScope(Frame frame, EntityRef entity)
        {
            var pointer = EntityRefExtensions.Get<IdentityComponent>(entity, frame);
            if (pointer == null) throw new InvalidOperationException("Identity component Has=true/Get=null; entity=" + entity.Raw);
            return *(EntityRef*)((byte*)pointer + 8);
        }

        private static unsafe IntegrationGroupComponent ReadIntegrationGroup(Frame frame, EntityRef entity)
        {
            var pointer = EntityRefExtensions.Get<IntegrationGroupComponent>(entity, frame);
            if (pointer == null) throw new InvalidOperationException("Integration group Has=true/Get=null; entity=" + entity.Raw);
            return *(IntegrationGroupComponent*)pointer;
        }

        internal static unsafe DynamicSpawnerDataRef ReadSourceSpawnerRef(Frame frame, EntityRef entity)
        {
            var pointer = EntityRefExtensions.Get<DynamicSpawnerComponent>(entity, frame);
            if (pointer == null) throw new InvalidOperationException("Dynamic spawner Has=true/Get=null; entity=" + entity.Raw);
            return *(DynamicSpawnerDataRef*)pointer;
        }

        internal static unsafe AssetRefNpcData ReadStoredNpcRef(Frame frame, EntityRef entity)
        {
            var pointer = EntityRefExtensions.Get<DynamicNpcSpawnerComponent>(entity, frame);
            if (pointer == null) throw new InvalidOperationException("NPC spawner Has=true/Get=null; entity=" + entity.Raw);
            return *(AssetRefNpcData*)((byte*)pointer + 16);
        }

        private static bool GeneratedEntryMatches(Frame frame, ThirdTrialStage stage)
        {
            var playlist = InfiniteDungeonAPI.GetRuntimePlaylist(frame);
            if (playlist == null) return false;
            int matches = 0;
            for (int i = 0; i < playlist.Count; ++i)
            {
                var entry = playlist[i];
                if (entry == null) throw new InvalidOperationException("Runtime playlist entry projection is null; index=" + i);
                if (entry.Chunk.Id.Value != stage.ChunkGuid) continue;
                ++matches;
                var pointer = entry.Nuggets;
                if (ReferenceEquals(pointer, null) || !(bool)pointer.Ptr) return false;
                var nuggets = frame.ResolveList(pointer);
                if (nuggets == null || nuggets.Count != stage.EntryNuggetGuids.Length) return false;
                var actual = new long[nuggets.Count];
                for (int j = 0; j < actual.Length; ++j) actual[j] = nuggets[j].Id.Value;
                if (!ThirdTrialSpawningPolicy.SameNuggets(stage.EntryNuggetGuids, actual)) return false;
            }
            return matches == 1;
        }

        // T-043 error rule (TrialErrorPolicy): this spawn is blocked (the original NPC never
        // spawns) and nothing else changes; there is no seal. A sticky seal in a process
        // static is not in the Frame or its snapshots, so a late joiner would never see it.
        // The private run's progress freeze is derived from the Frame instead
        // (ThirdTrialRuntime.BeforeRuleUpdate: private source and not Ready). Verified
        // frames only are logged, bounded.
        private static bool Block(Frame frame, ref EntityRef result, string reason)
        {
            result = default;
            try
            {
                bool verified = frame != null && frame.IsVerified;
                if (TrialErrorPolicy.ShouldReport(verified, Volatile.Read(ref _reportedBlocks)) &&
                    Interlocked.Increment(ref _reportedBlocks) <= TrialErrorPolicy.MaxVerifiedReports)
                    TrialRepairLog.Write("[third-spawn] BLOCKED source NPC on verified frame " + frame.Number + ": " + reason +
                        "; this spawn only, no seal. A Frame-content cause blocks it on every peer; a cause local to this peer MAY DESYNC");
            }
            catch { } // A diagnostic failure must not invoke the original NPC Spawn.
            return false;
        }

        internal static void StopWithoutNativeReads() => _enabled = false;
        internal static void Dispose()
        {
            _enabled = false;
            var harmony = _harmony;
            if (harmony == null) return;
            harmony.UnpatchSelf();
            _harmony = null;
            _catalog = null;
        }
    }
}
