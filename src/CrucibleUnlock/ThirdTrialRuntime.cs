using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // T-043: simulation readiness is decided from the CURRENT Frame's content only. Online,
    // the private playlist and restored NPC/controller assets in a Frame are rebuilt copies
    // (equal content, new native objects); this peer's InstanceDataStorage entries are
    // resolved through the Frame and compared by GUID. Unity view readiness, object
    // identity and pointer-keyed caches are never inputs to a simulation decision.
    internal static class ThirdTrialRuntime
    {
        private static volatile bool _enabled;
        private static volatile bool _initialized;
        private static int _generation;
        private static TrialContentOptions _options = TrialContentOptions.Strict;
        private static ThirdTrialCatalog _catalog;
        private static EnemyRestorationProfile[] _profiles;
        private static TrialPlaylistSpec _spec;
        private static TrialDependency[] _dependencies;
        private static TrialNpcSpec[] _npcSpecs;
        // GC root for the playlists this process created. Never read by readiness.
        private static readonly List<InfiniteDungeonPlaylist> CreatedPlaylists = new();
        private static readonly TrialReadinessCache Cache = new();
        private static readonly TrialReadinessLogGate LogGate = new();
        internal static bool Enabled => _enabled;
        internal static void Install()
        {
            _catalog=ThirdTrialCatalog.LoadEmbedded();
            var stageKeys=_catalog.Stages.SelectMany(x=>x.AllProfileKeys).ToArray();
            var catalogKeys=EnemyRestorationRuntime.Catalog.Profiles.Select(x=>x.Key).ToArray();
            if(stageKeys.Length!=catalogKeys.Length || !new HashSet<string>(stageKeys,StringComparer.Ordinal).SetEquals(catalogKeys))
                throw new InvalidOperationException("Third trial profile set does not match restored catalog.");
            _profiles=EnemyRestorationRuntime.Catalog.Profiles;
            _spec=TrialReadinessSpecs.ThirdPlaylist(_catalog);
            _dependencies=TrialReadinessSpecs.ThirdStaticDependencies(_catalog);
            _npcSpecs=TrialReadinessSpecs.ThirdNpcs(EnemyRestorationRuntime.Catalog);
            _initialized=false;
            Volatile.Write(ref _options,TrialContentOptions.Strict);
            Cache.Clear(); LogGate.Reset();
            var owner=new PatchOwner("NRFW.CrucibleUnlock.ThirdTrialRuntime");
            try
            {
                // InitializeContentSystem exports shared static caches with native
                // duplicate-key insertion. Run after that export, never ahead of it
                // from StartOfFrameSystem.OnInit, so Team and other shared refs are
                // adopted by pointer rather than pre-inserted then exported twice.
                TrialRepairLog.Patch(owner,typeof(InitializeContentSystem),"OnInit",new[]{typeof(Frame)},typeof(ThirdTrialRuntime),postfix:nameof(AfterInit));
                TrialRepairLog.Patch(owner,typeof(InfiniteDungeonRoguelitePlaylistRuleDirector),"UpdateActiveRun",new[]{typeof(Frame)},
                    typeof(ThirdTrialRuntime),prefix:nameof(BeforeRuleUpdate));
                _enabled=true;
            }
            catch { _enabled=false; owner.UnpatchSelf(); throw; }
        }
        private static bool BeforeRuleUpdate(Frame __0)
        {
            if(__0==null) return true;
            // Installed, OnInit succeeded and not sealed: fixed before the first frame
            // (a seal is only set from a verified frame). No Unity view state here.
            if(_enabled && _initialized) return true;
            // This native method only advances enemy clear/progress. Dungeon death,
            // disengage and exit handling remain in the separate main director.
            try
            {
                return ThirdTrialFailurePolicy.AllowRuleUpdate(InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value,false);
            }
            catch
            {
                // If no source can be read, its identity is unknown. Let the native
                // director's own active-source guard handle it; never freeze all trials.
                return true;
            }
        }
        // InitializeContentSystem.OnInit runs only from QuantumGame.OnGameStart on a
        // fresh Frame (a late joiner runs it before the snapshot is applied), so the
        // pointer checks inside storage/playlist registration see freshly added objects.
        private static void AfterInit(Frame __0)
        {
            if(!_enabled || __0==null) return;
            try
            {
                if(__0.DynamicAssetDB.FindAsset(new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid})!=null)
                    TrialRepairLog.Write("[third-trial] OnInit on a Frame that already holds the private playlist (not a fresh Frame); "+
                        "storage registration accepts only objects this process added and refuses rebuilt copies");
                EnemyRestorationRuntime.EnsureSimulationAssets(__0);
                ThirdTrialStoragePolicy.Ensure(EnemyRestorationRuntime.Catalog,new ThirdTrialStorageBackend(__0));
                EnsurePlaylist(__0);
                EnemyRestorationRuntime.PublishSimulationViews(__0, requireStorage: true);
                var options=OnlineCopyCheck(__0);
                var local=EvaluateContent(__0,options);
                if(local.State!=TrialFrameReadiness.Ready)
                    throw new InvalidOperationException("Third trial content check failed after bootstrap: "+local.State+" field="+local.Field);
                Volatile.Write(ref _options,options);
                Interlocked.Increment(ref _generation);
                Cache.Clear(); LogGate.Reset();
                _initialized=true;
                TrialRepairLog.Write("[third-trial] SIMULATION READY: " + _profiles.Length +
                    " profiles, " + _profiles.Length + " private behavior trees, default NPC blocks, " +
                    _catalog.Stages.Length + " dual-enemy arenas + native reward; source=" + ThirdTrialPolicy.PlaylistGuid +
                    "; readiness=Frame content; digest=" + local.Digest + "; predicate=" + options.Name + "; " + StorageIndexSummary(__0));
            }
            catch(Exception error) { Fail("Initialization failed: "+error); }
        }

        private static void EnsurePlaylist(Frame f)
        {
            var found=f.DynamicAssetDB.FindAsset(new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid});
            if(found!=null)
            {
                // Same rule as the readiness check: equal content is ours, whatever object holds it.
                var existing=TrialFrameReadinessPolicy.EvaluatePlaylist(TrialFrameContent.ReadPlaylist(found),_spec,Volatile.Read(ref _options),out string field);
                if(TrialFrameReadinessPolicy.DecideExisting(existing)!=TrialExistingAssetDecision.Accept)
                    throw new InvalidOperationException("Private playlist GUID collision: field="+field);
                TrialRepairLog.Write("[third-trial] private playlist already in this Frame with equal content; adopted without a second AddAsset");
                return;
            }
            var original=f.Context.ResourceManager.GetAsset(new AssetGuid {Value=ThirdTrialPolicy.TemplatePlaylistGuid})?.TryCast<InfiniteDungeonPlaylist>()
                ?? throw new InvalidOperationException("Second trial playlist template missing.");
            var serializer=f.Context.AssetSerializer;
            var copies=IAssetSerializerExtensions.AssetsFromByteArray(serializer,IAssetSerializerExtensions.AssetToByteArray(serializer,original));
            var copy=copies?.Length==1?copies[0]?.TryCast<InfiniteDungeonPlaylist>():null;
            if(copy==null || copy.Pointer==original.Pointer || copy.Entries==null || copy.Entries.Count!=8)
                throw new InvalidOperationException("Playlist deep clone failed.");
            var reward=copy.Entries[copy.Entries.Count-1];
            if(!reward.RandomizedFromType || (int)reward.FloorType!=4) throw new InvalidOperationException("Second trial reward changed.");
            var entries=new Il2CppSystem.Collections.Generic.List<InfiniteDungeonPlaylistEntry>();
            foreach(var stage in _catalog.Stages)
            {
                // Resolve every static dependency before registering this private source.
                RequireAsset<InfiniteDungeonFloorData>(f,stage.FloorGuid);
                foreach(long nugget in stage.EntryNuggetGuids) RequireAsset<NuggetData>(f,nugget);
                var nuggets=new Il2CppStructArray<AssetRefNuggetData>(stage.EntryNuggetGuids.Length);
                for(int i=0;i<nuggets.Length;i++) nuggets[i]=new AssetRefNuggetData { Id=new AssetGuid {Value=stage.EntryNuggetGuids[i]} };
                entries.Add(new InfiniteDungeonPlaylistEntry { RandomizedFromType=false, FloorType=(InfiniteDungeonFloorType)2,
                    SpecificFloor=new AssetRefInfiniteDungeonFloorData {Id=new AssetGuid {Value=stage.FloorGuid}}, Nuggets=nuggets });
            }
            RequireAsset<WorldSpawnPointData>(f,ThirdTrialPolicy.SpawnPointGuid);
            entries.Add(reward);
            copy.Entries=entries;
            copy.PlaylistType=(InfiniteDungeonPlaylistType)1;
            copy.SpawnPoint=new AssetRefWorldSpawnPointData {Id=new AssetGuid {Value=ThirdTrialPolicy.SpawnPointGuid}};
            copy.Path=ThirdTrialPolicy.Path;
            copy.Guid=new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid};
            if(!MatchesPlaylist(copy)) throw new InvalidOperationException("Prepared private playlist mismatch.");
            copy.Guid=default;
            // Add may throw after inserting. Retain the attempted private object,
            // never claim readiness or delete its cache-backed dependencies on failure.
            CreatedPlaylists.Add(copy);
            f.AddAsset(copy,new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid});
            // OnInit-only readback on the fresh Frame: AddAsset must have stored this object.
            var readback=f.DynamicAssetDB.FindAsset(new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid})?.TryCast<InfiniteDungeonPlaylist>();
            if(readback?.Pointer!=copy.Pointer || !MatchesPlaylist(readback))
                throw new InvalidOperationException("Private playlist Add readback failed.");
        }
        private static T RequireAsset<T>(Frame f,long guid) where T:AssetObject
        {
            return f.FindAsset<AssetObject>(new AssetGuid {Value=guid})?.TryCast<T>()
                ?? throw new InvalidOperationException("Missing playlist dependency "+typeof(T).Name+":"+guid);
        }
        private static bool MatchesPlaylist(InfiniteDungeonPlaylist p) =>
            TrialFrameReadinessPolicy.EvaluatePlaylist(TrialFrameContent.ReadPlaylist(p),_spec,TrialContentOptions.Strict,out _)==TrialFrameReadiness.Ready;

        // T-043 self-test: the private playlist and every restored NPC/controller asset must
        // keep each compared field through the game's asset serializer (the path Frame
        // snapshots take). Logged; on failure online Frames read Foreign and the third
        // offering fails closed online. Offline is unaffected.
        private static TrialContentOptions OnlineCopyCheck(Frame f)
        {
            try
            {
                var playlist=TrialFrameContent.ReadPlaylist(TrialFrameContent.RoundTrip(f,
                    f.DynamicAssetDB.FindAsset(new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid})));
                var npcs=new TrialNpcContent[_profiles.Length];
                for(int i=0;i<npcs.Length;i++)
                {
                    var p=_profiles[i];
                    var npc=TrialFrameContent.RoundTrip(f,f.DynamicAssetDB.FindAsset(new AssetGuid {Value=p.NpcGuid}));
                    var controller=TrialFrameContent.RoundTrip(f,f.DynamicAssetDB.FindAsset(new AssetGuid {Value=p.ControllerGuid}));
                    npcs[i]=TrialFrameContent.ReadNpc(f,p,npc,controller);
                }
                long missing=TrialFrameContent.FirstMissingDependency(f,_dependencies);
                var check=TrialFrameReadinessPolicy.CheckOnlineCopy(o=>TrialFrameReadinessPolicy.Evaluate(playlist,_spec,missing,npcs,_npcSpecs,o));
                var options=check.Ok?check.Options:TrialContentOptions.Strict;
                string liveDigest=EvaluateContent(f,options).Digest;
                if(check.Ok)
                    TrialRepairLog.Write("[third-trial] ONLINE-COPY CHECK ok"+
                        (check.PathDropped?" (AssetObject.Path not kept by the asset serializer; Path dropped from the content predicate)":"")+
                        "; assets="+(1+2*npcs.Length)+"; digest="+liveDigest+
                        (check.Copy.Digest!=liveDigest?"; WARNING copyDigest="+check.Copy.Digest+" differs outside the predicate":""));
                else
                    TrialRepairLog.Write("[third-trial] ONLINE-COPY CHECK FAILED field="+check.Field+
                        "; online Frames would read Foreign and the third offering fails closed online; offline is unaffected");
                return options;
            }
            catch(Exception error)
            {
                TrialRepairLog.Write("[third-trial] ONLINE-COPY CHECK FAILED exception="+error.GetType().Name+": "+error.Message+"; offline is unaffected");
                return TrialContentOptions.Strict;
            }
        }

        // This peer's InstanceDataStorage indices for the restored profiles. Native NPC
        // components carry these indices, so they must match on every online peer (same
        // plugin set and load order). Logged at OnInit so two players can compare.
        private static string StorageIndexSummary(Frame f)
        {
            try
            {
                var s=f.InstanceDataStorage;
                var text=new StringBuilder();
                static string Index(bool found,int index) => found?index.ToString(CultureInfo.InvariantCulture):"-";
                foreach(var p in _profiles)
                {
                    text.Append(Index(s.m_storageNpcData.m_lookup.TryGetValue(p.NpcGuid,out int npc),npc)).Append('/')
                        .Append(Index(s.m_storageEntityViewData.m_lookup.TryGetValue(p.ViewGuid,out int view),view)).Append('/')
                        .Append(Index(s.m_storageControllerData.m_lookup.TryGetValue(p.ControllerGuid,out int controller),controller)).Append('/')
                        .Append(Index(s.m_storageRuntimeNpcAttachments.m_lookup.TryGetValue(p.NpcGuid,out int block),block)).Append('/')
                        .Append(Index(s.m_storageTree.m_lookup.TryGetValue(p.ControllerGuid,out int tree),tree)).Append(';');
                }
                string list=text.ToString();
                return "storageIndex digest="+TrialFrameReadinessPolicy.Fnv64(list)+" npc/view/controller/block/tree="+list;
            }
            catch(Exception error) { return "storageIndex unavailable: "+error.GetType().Name; }
        }

        private static TrialReadinessResult EvaluateContent(Frame frame,TrialContentOptions options)
        {
            var playlist=TrialFrameContent.ReadPlaylist(frame.DynamicAssetDB.FindAsset(new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid}));
            // Skip the per-profile reads when the private source already fails.
            if(TrialFrameReadinessPolicy.EvaluatePlaylist(playlist,_spec,options,out _)!=TrialFrameReadiness.Ready)
                return TrialFrameReadinessPolicy.Evaluate(playlist,_spec,0,null,_npcSpecs,options);
            long missing=TrialFrameContent.FirstMissingDependency(frame,_dependencies);
            if(missing!=0) return TrialFrameReadinessPolicy.Evaluate(playlist,_spec,missing,null,_npcSpecs,options);
            var npcs=new TrialNpcContent[_profiles.Length];
            for(int i=0;i<npcs.Length;i++)
            {
                var p=_profiles[i];
                npcs[i]=TrialFrameContent.ReadNpc(frame,p,
                    frame.DynamicAssetDB.FindAsset(new AssetGuid {Value=p.NpcGuid}),
                    frame.DynamicAssetDB.FindAsset(new AssetGuid {Value=p.ControllerGuid}));
            }
            return TrialFrameReadinessPolicy.Evaluate(playlist,_spec,0,npcs,_npcSpecs,options);
        }

        // Simulation-side readiness. Inputs: the Frame's content, plus "installed, OnInit
        // succeeded, not sealed", which is fixed before the first frame (a seal is only
        // ever set from a verified frame). Memoized per (generation, Number, IsVerified).
        internal static TrialReadinessResult Evaluate(Frame frame)
        {
            if(frame==null) return TrialReadinessResult.Sealed;
            bool verified=frame.IsVerified;
            int number=frame.Number;
            if(!_enabled || !_initialized)
            {
                if(verified) LogState(number,TrialReadinessResult.Sealed);
                return TrialReadinessResult.Sealed;
            }
            int generation=Volatile.Read(ref _generation);
            if(Cache.TryGet(generation,number,verified,out var cached)) return cached;
            var result=EvaluateContent(frame,Volatile.Read(ref _options));
            Cache.Store(generation,number,verified,result);
            if(verified) LogState(number,result);
            return result;
        }
        internal static bool IsFrameReady(Frame frame) => frame!=null && Evaluate(frame).State==TrialFrameReadiness.Ready;
        internal static InfiniteDungeonPlaylist ResolveReadyPlaylist(Frame f) => IsFrameReady(f)?f.DynamicAssetDB.FindAsset(new AssetGuid {Value=ThirdTrialPolicy.PlaylistGuid}).Cast<InfiniteDungeonPlaylist>():null;
        internal static bool TryGetNpc(Frame f,string key,out AssetRefNpcData npc)
        {
            npc=default;
            return IsFrameReady(f) && EnemyRestorationRuntime.TryGetNpc(f,key,out npc);
        }

        // Verified frames only; one record per state change.
        private static void LogState(int frameNumber,TrialReadinessResult result)
        {
            if(!LogGate.ShouldLog(result.LogKey)) return;
            string text;
            if(result.IsSealed)
                text="SEALED: third-trial module unavailable on this peer (installation/OnInit failed or a verified-frame block/error); completion reads false and original Horde blocked";
            else if(result.State==TrialFrameReadiness.Ready)
                text="READY (content) private ten-room playlist and "+_profiles.Length+" restored profiles match by content; digest="+result.Digest+"; predicate="+result.Options.Name;
            else if(result.State==TrialFrameReadiness.Absent)
                text="WAIT (absent) private third-trial playlist is not in this Frame; offering fails closed";
            else
                text="FOREIGN (content mismatch) field="+result.Field+"; digest="+result.Digest+"; offering fails closed (every player needs the same Crucible Unlock build)";
            TrialRepairLog.Write("[third-entry] "+text+"; frame="+frameNumber+"; step="+ThirdTrialPolicy.ThirdStepGuid+"; source="+ThirdTrialPolicy.PlaylistGuid);
        }
        internal static void Fail(string reason)
        {
            if(!_enabled) return;
            _enabled=false;
            Cache.Clear();
            TrialRepairLog.Write("[third-trial] UNAVAILABLE; third entrance sealed, original NPC spawn blocked: "+reason);
        }
        internal static void StopWithoutNativeReads() => _enabled=false;
    }
}
