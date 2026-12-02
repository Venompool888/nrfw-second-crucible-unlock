using System;
using System.Linq;
using CrucibleUnlock;

// T-043: Frame-content readiness. No game assembly, no native object identity.
internal static class TrialFrameReadinessPolicyTests
{
    private static int _checks;

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        _checks++;
    }

    // What a peer reads from its own Frame: a fresh object graph every call, so two
    // calls model the host's original and a snapshot copy with equal content.
    private static TrialPlaylistContent FourthFrameCopy() => new TrialPlaylistContent
    {
        Guid = FourthTrialPolicy.PrivatePlaylistGuid,
        Path = FourthTrialPolicy.Path,
        PlaylistType = 2,
        SpawnPoint = FourthTrialPolicy.SpawnPointGuid,
        DisableLootDrops = true,
        Entries = new[]
        {
            new TrialPlaylistEntryContent
            {
                FloorType = 4, SpecificFloor = FourthTrialPolicy.BossFloorGuid,
                Nuggets = new[] { FourthTrialPolicy.ExecutionerNuggetGuid }
            },
            new TrialPlaylistEntryContent { RandomizedFromType = true, FloorType = 4, SpecificFloor = 777, Nuggets = new long[] { 1, 2 } }
        }
    };

    private static TrialPlaylistContent ThirdFrameCopy(TrialPlaylistSpec spec) => new TrialPlaylistContent
    {
        Guid = spec.Guid, Path = spec.Path, PlaylistType = spec.PlaylistType, SpawnPoint = spec.SpawnPoint,
        DisableLootDrops = true, RespiteX = 5, RespiteY = 5,
        Entries = spec.Entries.Select(e => new TrialPlaylistEntryContent
        {
            RandomizedFromType = e.RandomizedFromType, FloorType = e.FloorType,
            SpecificFloor = e.CheckFloorAndNuggets ? e.SpecificFloor : 99,
            Nuggets = e.CheckFloorAndNuggets ? (long[])e.Nuggets.Clone() : new long[] { 98 }
        }).ToArray()
    };

    private static TrialNpcContent NpcCopy(TrialNpcSpec s) => new TrialNpcContent
    {
        NpcPresent = true, NpcGuid = s.NpcGuid, NpcPath = s.NpcPath, Host = s.Host, Controller = s.Controller, Team = s.Team,
        StorageNpcGuid = s.NpcGuid, StorageNpcPath = s.NpcPath, BlockId = s.NpcGuid, BlockNpcGuid = s.NpcGuid,
        ControllerPresent = true, ControllerGuid = s.Controller, ControllerPath = s.ControllerPath, TreeOwnerGuid = s.Controller
    };

    private static TrialReadinessResult Fourth(TrialPlaylistContent p, long missing = 0, TrialContentOptions o = null) =>
        TrialFrameReadinessPolicy.Evaluate(p, TrialReadinessSpecs.FourthPlaylist(), missing, null, null, o ?? TrialContentOptions.Strict);

    private static void ForeignField(string field, Action<TrialPlaylistContent> change)
    {
        var p = FourthFrameCopy();
        change(p);
        var r = Fourth(p);
        Check(r.State == TrialFrameReadiness.Foreign && r.Field == field, "fourth foreign " + field + " (got " + r.State + "/" + r.Field + ")");
    }

    internal static void Run()
    {
        // Identity independence: two distinct, content-equal reads are both Ready and
        // produce the same digest (host original vs snapshot copy).
        var a = Fourth(FourthFrameCopy());
        var b = Fourth(FourthFrameCopy());
        Check(a.State == TrialFrameReadiness.Ready && b.State == TrialFrameReadiness.Ready, "content-equal distinct objects are Ready");
        Check(a.Digest == b.Digest && a.Digest.Length == 16 && a.Digest != "0000000000000000", "equal content gives equal 16-hex digest");
        Check(a.Digest == TrialFrameReadinessPolicy.Digest(Fourth(FourthFrameCopy())), "digest is stable across evaluations");
        Check(TrialFrameReadinessPolicy.Fnv64("") == "cbf29ce484222325", "FNV-1a 64 offset basis (process-independent)");
        Check(TrialFrameReadinessPolicy.Fnv64("a") == "af63dc4c8601ec8c", "FNV-1a 64 known vector");

        // Absent fails closed and is reported as absent, not as foreign.
        var absent = Fourth(null);
        Check(absent.State == TrialFrameReadiness.Absent && absent.Field == "asset", "missing private playlist is Absent");
        Check(absent.LogKey != a.LogKey && absent.Digest != a.Digest, "absent and ready log differently");

        // Foreign per field.
        ForeignField("Type", p => p.IsPlaylist = false);
        ForeignField("Guid", p => p.Guid = FourthTrialPolicy.OriginalPlaylistGuid);
        ForeignField("Path", p => p.Path = "fourth-trial/other");
        ForeignField("PlaylistType", p => p.PlaylistType = 1);
        ForeignField("SpawnPoint", p => p.SpawnPoint = 1);
        ForeignField("DisableLootDrops", p => p.DisableLootDrops = false);
        ForeignField("DisableHealingItemsUsage", p => p.DisableHealingItemsUsage = true);
        ForeignField("DisableExperienceGain", p => p.DisableExperienceGain = true);
        ForeignField("RespiteRoomRange", p => p.RespiteY = 1);
        ForeignField("Entries.Count", p => p.Entries = p.Entries.Take(1).ToArray());
        ForeignField("Entries.Count", p => p.Entries = null);
        ForeignField("Entries[0]", p => p.Entries[0] = null);
        ForeignField("Entries[0].RandomizedFromType", p => p.Entries[0].RandomizedFromType = true);
        ForeignField("Entries[0].FloorType", p => p.Entries[0].FloorType = 3);
        ForeignField("Entries[0].SpecificFloor", p => p.Entries[0].SpecificFloor = 5);
        ForeignField("Entries[0].Nuggets.Count", p => p.Entries[0].Nuggets = null);
        ForeignField("Entries[0].Nuggets[0]", p => p.Entries[0].Nuggets[0] = 5);
        ForeignField("Entries[1].RandomizedFromType", p => p.Entries[1].RandomizedFromType = false);
        ForeignField("Entries[1].FloorType", p => p.Entries[1].FloorType = 2);
        var reward = FourthFrameCopy(); reward.Entries[1].SpecificFloor = 12345; reward.Entries[1].Nuggets = null;
        Check(Fourth(reward).State == TrialFrameReadiness.Ready, "native reward floor/nuggets are not part of the predicate");
        var dependency = Fourth(FourthFrameCopy(), FourthTrialPolicy.BossFloorGuid);
        Check(dependency.State == TrialFrameReadiness.Foreign && dependency.Field == "Dependency:" + FourthTrialPolicy.BossFloorGuid,
            "missing static dependency is Foreign");
        Check(Fourth(null, FourthTrialPolicy.BossFloorGuid).State == TrialFrameReadiness.Absent, "absent wins over missing dependency");

        // Path option: chosen only by the OnInit self-test.
        var noPath = FourthFrameCopy(); noPath.Path = null;
        Check(Fourth(noPath).Field == "Path" && Fourth(noPath, 0, TrialContentOptions.WithoutPath).State == TrialFrameReadiness.Ready,
            "WithoutPath ignores only Path");
        Check(Fourth(FourthFrameCopy(), 0, TrialContentOptions.WithoutPath).Digest != a.Digest, "digest follows the predicate fields");

        // Existing asset at OnInit: equal content accepted, different content collides.
        Check(TrialFrameReadinessPolicy.DecideExisting(TrialFrameReadiness.Absent) == TrialExistingAssetDecision.Create, "absent -> create");
        Check(TrialFrameReadinessPolicy.DecideExisting(TrialFrameReadiness.Ready) == TrialExistingAssetDecision.Accept, "content-equal -> accept");
        Check(TrialFrameReadinessPolicy.DecideExisting(TrialFrameReadiness.Foreign) == TrialExistingAssetDecision.Collision, "content-different -> collision");

        var keepersSpec = TrialReadinessSpecs.FourthKeepersPlaylist();
        var classicSpec = TrialReadinessSpecs.FourthPlaylist();
        Check(classicSpec.Entries.Length == 2 && classicSpec.Path == FourthTrialPolicy.Path,
            "classic fourth spec keeps its two entries and path");
        Check(keepersSpec.Entries.Length == 3 && keepersSpec.Path == FourthKeepersPolicy.Path && keepersSpec.Guid == classicSpec.Guid,
            "Keepers spec adds one entry and has its own path but keeps the private playlist GUID");
        var keepersArena = keepersSpec.Entries[0];
        Check(!keepersArena.RandomizedFromType && keepersArena.CheckFloorAndNuggets && keepersArena.FloorType == 2 &&
              keepersArena.SpecificFloor == FourthKeepersPolicy.ArenaFloorGuid && keepersArena.Nuggets.SequenceEqual(new[]
              {
                  FourthKeepersPolicy.ArenaNuggetGuid, FourthKeepersPolicy.ArenaLightsNuggetGuid, FourthKeepersPolicy.ArenaEnvironmentNuggetGuid
              }), "Keepers entry 0 is the fixed arena with three ordered nuggets");
        var brokenVow = keepersSpec.Entries[1];
        var classicBoss = classicSpec.Entries[0];
        Check(brokenVow.RandomizedFromType == classicBoss.RandomizedFromType && brokenVow.FloorType == classicBoss.FloorType &&
              brokenVow.CheckFloorAndNuggets == classicBoss.CheckFloorAndNuggets && brokenVow.SpecificFloor == classicBoss.SpecificFloor &&
              brokenVow.Nuggets.SequenceEqual(classicBoss.Nuggets), "Keepers entry 1 matches classic entry 0");
        var keepersReward = keepersSpec.Entries[2];
        Check(keepersReward.RandomizedFromType && keepersReward.FloorType == 4 && !keepersReward.CheckFloorAndNuggets,
            "Keepers entry 2 is the native randomized reward");
        Check(TrialReadinessSpecs.FourthKeepersStaticDependencies().Length == 7, "Keepers static dependencies");

        // Third trial: real embedded catalogs, seven arenas + reward, fourteen profiles.
        var rooms = ThirdTrialCatalog.LoadEmbedded();
        var catalog = EnemyRestorationCatalog.Load();
        var thirdSpec = TrialReadinessSpecs.ThirdPlaylist(rooms);
        var npcSpecs = TrialReadinessSpecs.ThirdNpcs(catalog);
        Check(thirdSpec.Entries.Length == 8 && thirdSpec.PlaylistType == 1 && thirdSpec.RespiteX == 5 && thirdSpec.RespiteY == 5 &&
              thirdSpec.Guid == ThirdTrialPolicy.PlaylistGuid && !thirdSpec.Entries[7].CheckFloorAndNuggets, "third spec shape");
        Check(npcSpecs.Length == 14 && npcSpecs.All(s => s.NpcPath.EndsWith("/npc") && s.ControllerPath.EndsWith("/controller")), "fourteen NPC specs");
        var deps = TrialReadinessSpecs.ThirdStaticDependencies(rooms);
        Check(deps.Count(d => d.Kind == TrialDependencyKind.Floor) == 7 && deps.Count(d => d.Kind == TrialDependencyKind.SpawnPoint) == 1 &&
              deps.Count(d => d.Kind == TrialDependencyKind.Nugget) == rooms.Stages.Sum(s => s.EntryNuggetGuids.Length), "third static dependencies");
        Check(TrialReadinessSpecs.FourthStaticDependencies().Length == 3, "fourth static dependencies");
        TrialReadinessResult Third(Action<TrialPlaylistContent, TrialNpcContent[]> change = null, TrialContentOptions o = null)
        {
            var p = ThirdFrameCopy(thirdSpec);
            var n = npcSpecs.Select(NpcCopy).ToArray();
            change?.Invoke(p, n);
            return TrialFrameReadinessPolicy.Evaluate(p, thirdSpec, 0, n, npcSpecs, o ?? TrialContentOptions.Strict);
        }
        var t1 = Third(); var t2 = Third();
        Check(t1.State == TrialFrameReadiness.Ready && t1.Digest == t2.Digest, "third content-equal copies Ready with equal digest");
        string key = "[" + npcSpecs[9].Key + "]";
        void ThirdForeign(string field, Action<TrialNpcContent> change)
        {
            var r = Third((p, n) => change(n[9]));
            Check(r.State == TrialFrameReadiness.Foreign && r.Field == field, "third foreign " + field + " (got " + r.State + "/" + r.Field + ")");
        }
        ThirdForeign("Npc" + key, n => n.NpcPresent = false);
        ThirdForeign("Npc" + key + ".Guid", n => n.NpcGuid = 1);
        ThirdForeign("Npc" + key + ".Path", n => n.NpcPath = "x");
        ThirdForeign("Npc" + key + ".EntityData", n => n.Host = 1);
        ThirdForeign("Npc" + key + ".ControllerData", n => n.Controller = 1);
        ThirdForeign("Npc" + key + ".TeamData", n => n.Team = 1);
        ThirdForeign("StorageNpc" + key, n => n.StorageNpcGuid = 0);
        ThirdForeign("StorageNpc" + key + ".Path", n => n.StorageNpcPath = null);
        ThirdForeign("Block" + key, n => n.BlockId = 0);
        ThirdForeign("Block" + key + ".NpcData", n => n.BlockNpcGuid = 0);
        ThirdForeign("Controller" + key, n => n.ControllerPresent = false);
        ThirdForeign("Controller" + key + ".Guid", n => n.ControllerGuid = 1);
        ThirdForeign("Controller" + key + ".Path", n => n.ControllerPath = "x");
        ThirdForeign("Tree" + key, n => n.TreeOwnerGuid = 0);
        Check(TrialFrameReadinessPolicy.Evaluate(ThirdFrameCopy(thirdSpec), thirdSpec, 0, null, npcSpecs, null).Field == "Npcs.Count",
            "third without NPC reads is Foreign");
        var arena = Third((p, n) => p.Entries[3].Nuggets[0] = 1);
        Check(arena.State == TrialFrameReadiness.Foreign && arena.Field == "Entries[3].Nuggets[0]", "third arena nugget order compared");
        Check(TrialFrameReadinessPolicy.Evaluate(null, thirdSpec, 0, null, npcSpecs, null).State == TrialFrameReadiness.Absent, "third absent");

        // Online-copy self-test.
        var ok = TrialFrameReadinessPolicy.CheckOnlineCopy(o => Fourth(FourthFrameCopy(), 0, o));
        Check(ok.Ok && !ok.PathDropped && ok.Options == TrialContentOptions.Strict, "round trip keeps every field: strict predicate");
        var dropped = TrialFrameReadinessPolicy.CheckOnlineCopy(o => Fourth(noPath, 0, o));
        Check(dropped.Ok && dropped.PathDropped && dropped.Options == TrialContentOptions.WithoutPath && dropped.Field == "Path",
            "round trip loses only Path: Path dropped from the predicate");
        var npcPath = TrialFrameReadinessPolicy.CheckOnlineCopy(o => Third((p, n) => { foreach (var x in n) { x.NpcPath = null; x.ControllerPath = null; } p.Path = null; }, o));
        Check(npcPath.Ok && npcPath.PathDropped, "NPC/controller Path loss also handled by the Path option");
        var lost = FourthFrameCopy(); lost.Path = null; lost.SpawnPoint = 0;
        var failed = TrialFrameReadinessPolicy.CheckOnlineCopy(o => Fourth(lost, 0, o));
        Check(!failed.Ok && failed.Field == "SpawnPoint", "round trip loses a real field: failure names it");
        var failedStrict = TrialFrameReadinessPolicy.CheckOnlineCopy(o => Fourth(new TrialPlaylistContent(), 0, o));
        Check(!failedStrict.Ok && failedStrict.Field == "Guid", "non-path failure reported without retry");
        Check(TrialFrameReadinessPolicy.IsPathField("Npc[x].Path") && !TrialFrameReadinessPolicy.IsPathField("SpawnPoint") &&
              !TrialFrameReadinessPolicy.IsPathField(null), "path field detection");

        // Per-frame memo: keyed only by generation, frame number and verified flag.
        var cache = new TrialReadinessCache();
        Check(!cache.TryGet(1, 10, true, out _), "empty cache misses");
        cache.Store(1, 10, true, a);
        Check(cache.TryGet(1, 10, true, out var hit) && ReferenceEquals(hit, a), "same generation/number/verified hits");
        Check(!cache.TryGet(1, 10, false, out _), "predicted slot independent of verified slot");
        Check(!cache.TryGet(1, 11, true, out _) && !cache.TryGet(2, 10, true, out _), "new frame or new OnInit generation misses");
        cache.Store(1, 10, false, absent);
        Check(cache.TryGet(1, 10, false, out var predicted) && ReferenceEquals(predicted, absent) &&
              cache.TryGet(1, 10, true, out hit) && ReferenceEquals(hit, a), "verified and predicted entries kept apart");
        cache.Clear();
        Check(!cache.TryGet(1, 10, true, out _) && !cache.TryGet(1, 10, false, out _), "clear drops both");

        // Log gate: once per state change, bounded.
        var gate = new TrialReadinessLogGate();
        Check(gate.ShouldLog(a.LogKey) && !gate.ShouldLog(a.LogKey), "same state logs once");
        Check(gate.ShouldLog(absent.LogKey) && gate.ShouldLog(a.LogKey), "each change logs");
        for (int i = 0; i < 100; ++i) gate.ShouldLog("k" + i);
        Check(!gate.ShouldLog("final"), "bounded per game");
        gate.Reset();
        Check(gate.ShouldLog(a.LogKey), "reset at OnInit");
        Check(TrialReadinessResult.Sealed.IsSealed && TrialReadinessResult.Sealed.State != TrialFrameReadiness.Ready &&
              TrialReadinessResult.Sealed.LogKey == "SEALED", "sealed is never Ready");

        // T-043 review: the spawn lookup shares the readiness predicate for the Frame's NpcData,
        // including the OnInit-chosen Path option; storage/controller parts stay readiness-only.
        var spawnSpec = npcSpecs[4];
        var spawnNpc = NpcCopy(spawnSpec);
        Check(TrialFrameReadinessPolicy.NpcAssetMismatch(spawnNpc, spawnSpec, TrialContentOptions.Strict) == null, "spawn lookup: content-equal NPC accepted");
        spawnNpc.NpcPath = null;
        Check(TrialFrameReadinessPolicy.NpcAssetMismatch(spawnNpc, spawnSpec, TrialContentOptions.Strict) == "Npc[" + spawnSpec.Key + "].Path" &&
              TrialFrameReadinessPolicy.NpcAssetMismatch(spawnNpc, spawnSpec, TrialContentOptions.WithoutPath) == null,
            "spawn lookup: Path-less copy rejected under strict, accepted under without-path (same as readiness)");
        Check(TrialFrameReadinessPolicy.NpcMismatch(spawnNpc, spawnSpec, TrialContentOptions.WithoutPath) == null,
            "readiness and spawn lookup agree on a Path-less copy under without-path");
        spawnNpc.Host = 1;
        Check(TrialFrameReadinessPolicy.NpcAssetMismatch(spawnNpc, spawnSpec, TrialContentOptions.WithoutPath) == "Npc[" + spawnSpec.Key + "].EntityData",
            "spawn lookup: host still compared without Path");
        Check(TrialFrameReadinessPolicy.NpcAssetMismatch(null, spawnSpec, null) == "Npc[" + spawnSpec.Key + "]", "spawn lookup: absent NPC rejected");
        var storageOnly = NpcCopy(spawnSpec); storageOnly.StorageNpcGuid = 0; storageOnly.TreeOwnerGuid = 0;
        Check(TrialFrameReadinessPolicy.NpcAssetMismatch(storageOnly, spawnSpec, TrialContentOptions.Strict) == null,
            "spawn lookup reads only the Frame's NpcData (storage is checked by readiness)");

        // T-043 review: module gate. Sealed = not installed or this game's OnInit failed;
        // online-copy failure = Foreign for every Frame; otherwise the Frame content decides.
        int evaluations = 0;
        TrialReadinessResult Content() { ++evaluations; return a; }
        Check(TrialModuleGate.Decide(false, true, null, Content).IsSealed && TrialModuleGate.Decide(true, false, null, Content).IsSealed &&
              evaluations == 0, "gate: not installed / OnInit failed is Sealed without reading the Frame");
        var copyFailure = TrialModuleGate.Decide(true, true, "SpawnPoint", Content);
        var copyFailure2 = TrialModuleGate.Decide(true, true, "SpawnPoint", () => absent);
        Check(copyFailure.State == TrialFrameReadiness.Foreign && !copyFailure.IsSealed && copyFailure.Field == "online-copy:SpawnPoint" &&
              copyFailure2.Field == copyFailure.Field && copyFailure.LogKey == copyFailure2.LogKey && evaluations == 0,
            "gate: online-copy failure gives the same Foreign answer whatever the Frame holds");
        Check(ReferenceEquals(TrialModuleGate.Decide(true, true, null, Content), a) && evaluations == 1, "gate: otherwise Frame content decides");
        Check(TrialModuleGate.Decide(true, true, null, () => null).IsSealed, "gate: no content result fails closed");

        // T-043 review: no latch. Reports follow verified frames only and are bounded.
        Check(TrialErrorPolicy.ShouldReport(true, 0) && !TrialErrorPolicy.ShouldReport(false, 0), "errors reported on verified frames only");
        Check(TrialErrorPolicy.ShouldReport(true, TrialErrorPolicy.MaxVerifiedReports - 1) &&
              !TrialErrorPolicy.ShouldReport(true, TrialErrorPolicy.MaxVerifiedReports), "error reports bounded");
        Check(ThirdTrialFailurePolicy.AllowRuleUpdate(ThirdTrialPolicy.PlaylistGuid, true) &&
              !ThirdTrialFailurePolicy.AllowRuleUpdate(ThirdTrialPolicy.PlaylistGuid, false) &&
              ThirdTrialFailurePolicy.AllowRuleUpdate(ThirdTrialPolicy.TemplatePlaylistGuid, false),
            "private progress freezes exactly when this Frame is not Ready; other sources never freeze");

        Console.WriteLine("PASS: " + _checks + " T-043 Frame-content readiness checks; no game assemblies loaded.");
    }
}
